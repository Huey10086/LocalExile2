using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit;
namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void Wand_and_sceptre_through_cursor_quick_equip_both_sets_and_reload()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var wand = types.Values.First(t => t.Hash == 303032520u);
        var rod = types.Values.First(t => t.Hash == 3978822596u);
        var varieties = Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath));
        var levels = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
        var row = Poe2Classes.Of(CharacterClass.Witch);
        var sheet = Poe2CharacterStats.For(row, 1);
        var player = new PlayerObjectPoe2(200, 200, (uint)sheet.MaximumLife, ClassRow: row.Index,
            Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(row, wand)],
            Skills: Poe2StartingSkills.For(row, wand), Visible: [Poe2Items.Visible(wand)]);
        var saves = new List<IReadOnlyList<SavedItem>>();
        InstanceSessionPoe2 Load(IEnumerable<SavedItem> gear)
        {
            var s = new InstanceSessionPoe2(player, itemTypes: types, gemTable: gems, items: gear, onItems: saves.Add)
            { SendEquipmentLook = true, SendHandLooks = true, CombatRules = true, MinionOf = (id, l) => Poe2Monsters.InArea([new(id, null, null, 0, 0, 0)], varieties, l, levels, new List<string>()).FirstOrDefault() };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        var sess = Load([new(3, 0, 0, wand.Hash, 1), new(13, 0, 0, rod.Hash, 1)]);
        const uint off = Poe2StartingSkills.OffHandGrantedSkillId, main = Poe2StartingSkills.WeaponGrantedSkillId;
        double now = 0;
        void Step(string title, byte[]? request = null)
        {
            var reply = request == null ? Array.Empty<byte[]>() : sess.Handle(request, now).ToArray();
            for (int i = 0; i < 5; i++) sess.Tick(now += 0.4);
            uint? W(byte r) => sess.Worn[r].SingleOrDefault()?.Item.TypeHash;
            output.WriteLine($"GEAR {title} main={W(2)} off={W(3)} cursor={sess.Held?.Item.TypeHash} bag={sess.MainInventory.Count} spirit={sess.SpiritMaximum} skills={sess.PlayerSkills.Count} pets={sess.MinionsOf(main).Count}/{sess.MinionsOf(off).Count} writes={saves.Count} replies={string.Join(',', reply.Select(m => Convert.ToHexString(m.AsSpan(0, 2))))}");
        }
        byte[] Pickup(uint inv, uint item) => Convert.FromHexString($"003900{inv:X8}{item:X8}00000000FF0000");
        byte[] Place(uint inv) => Convert.FromHexString($"003800{inv:X8}000000000000000000FF0000");
        Step("login");
        Step("take", Pickup(1, sess.MainInventory.Single().Id));
        Step("right", Place(4));
        Assert.Equal(rod.Hash, sess.Worn[3].SingleOrDefault()?.Item.TypeHash);
        void Check()
        {
            Assert.Equal(wand.Hash, sess.Worn[2].Single().Item.TypeHash);
            Assert.Equal(rod.Hash, sess.Worn[3].Single().Item.TypeHash);
            Assert.Null(sess.Held);
            Assert.Equal(100, sess.SpiritMaximum);
            Assert.Equal(0, sess.SpiritReserved);
            Assert.Single(sess.PlayerSkills, sk => sk.Id == main);
            var grant = Assert.Single(sess.PlayerSkills, sk => sk.Id == off);
            Assert.True(grant.Minion);
            var wire = new BlobWriter();
            ActorSkillsPoe2.WriteRecord(wire, grant);
            Assert.Equal(33, wire.ToArray().Length);
            Assert.Equal(2, sess.MinionsOf(off).Count);
            Assert.Empty(sess.MinionsOf(main));
        }
        Check();
        sess = Load(saves.Last()); now = 0;
        Step("reload");
        Check();
        Step("unequip", Pickup(4, sess.Worn[3].Single().Id));
        Assert.Empty(sess.MinionsOf(off));
        Assert.DoesNotContain(sess.PlayerSkills, sk => sk.Id == off);
        Assert.Equal(0, sess.SpiritMaximum);
        Step("left", Place(3));
        Assert.Equal(wand.Hash, sess.Held?.Item.TypeHash);
        Assert.True(sess.PlayerSkills.Single(sk => sk.Id == main).Minion);
        Assert.Equal(2, sess.MinionsOf(main).Count);
        Assert.Equal(100, sess.SpiritMaximum);
        Step("left-again", Place(3));
        Assert.Empty(sess.MinionsOf(main));
        Step("right-again", Place(4));
        Check();
        Step("deactivate", [0, 0xfe, 0, 1]);
        Assert.Equal(0, sess.SpiritMaximum);
        Assert.Empty(sess.MinionsOf(off));
        Step("reactivate", [0, 0xfe, 0, 0]);
        Check();
        var xbow = types.Values.First(t => t.Name == "Makeshift Crossbow");
        var wards = types.Values.Where(t => t.ClassName == "Sceptre").ToArray();
        var wands = types.Values.Where(t => t.ClassName == "Wand").ToArray();
        foreach (var w in wands)
            foreach (var r in wards)
            {
                Assert.True(Poe2Equipment.Fits(r, 3) && Poe2Equipment.Fits(r, 15) && Poe2Equipment.Together(w, r));
                Assert.False(Poe2Equipment.Fits(w, 3) || Poe2Equipment.Together(xbow, r) || Poe2Equipment.Together(r, r));
            }
        output.WriteLine($"GEAR {wands.Length}x{wards.Length} pair rules checked on each set");
        sess = Load([new(15, 0, 0, wand.Hash, 1), new(1, 0, 0, rod.Hash, 1)]);
        now = 0;
        Step("quick-setII", Convert.FromHexString($"0035000000000001{sess.MainInventory.Single().Id:X8}00000010"));
        Assert.Equal(rod.Hash, sess.Worn[15].Single().Item.TypeHash);
        Assert.Equal(0, sess.SpiritMaximum);
        Step("activate-setII", [0, 0xfe, 0, 1]);
        Assert.Equal(2, sess.MinionsOf(off).Count);
        Assert.Equal(100, sess.SpiritMaximum);
        sess = Load([new(3, 0, 0, wand.Hash, 1), new(1, 0, 0, rod.Hash, 1), new(1, 3, 0, xbow.Hash, 1)]);
        now = 0;
        Step("grid-pick", Convert.FromHexString($"002A0027800001{sess.MainInventory.Single(e => e.Item.TypeHash == rod.Hash).Id:X8}000000"));
        Step("grid-place", Convert.FromHexString("002C00278000040000000000000000000000"));
        Check();
        Step("take-crossbow", Pickup(1, sess.MainInventory.Single().Id));
        var writes = saves.Count;
        Assert.Empty(sess.Handle(Place(3), now));
        Assert.Equal(writes, saves.Count);
        Assert.Equal(xbow.Hash, sess.Held?.Item.TypeHash);
        Assert.Equal(wand.Hash, sess.Worn[2].Single().Item.TypeHash);
        Assert.Equal(rod.Hash, sess.Worn[3].Single().Item.TypeHash);
        Step("return-crossbow", Place(1));
        Check();
        Step("remove-wand", Pickup(3, sess.Worn[2].Single().Id));
        Assert.Equal(rod.Hash, sess.Worn[3].Single().Item.TypeHash);
        Assert.Equal(2, sess.MinionsOf(off).Count);
        Assert.Empty(sess.Handle(Place(4), now));
        Step("return-wand", Place(3));
        Check();
        for (int i = 0; i < 30; i++)
        {
            sess.Handle(Pickup(4, sess.Worn[3].Single().Id), now);
            sess.Handle(Place(3), now);
            sess.Handle(Place(3), now);
            sess.Handle(Place(4), now);
            sess.Tick(now += 0.6);
            Check();
            Assert.Equal(3, saves.Last().Count);
        }
        Step("stress-finish");
    }
}
