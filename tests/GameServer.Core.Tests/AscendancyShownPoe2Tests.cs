using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;

namespace GameServer.Core.Tests;

/// <summary>The ascendancy in the class byte of the player's object, of its update and of the character list: the client's panel said "Level 100
/// Ranger" of a Deadeye. Withheld until the lab has seen it (<see cref="InstanceSessionPoe2.AscendancyShown"/>).</summary>
public class AscendancyShownPoe2Tests
{
    const byte Ranger = 2, Deadeye = 1, DeadeyeRow = 7;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>(), new Dictionary<ushort, IReadOnlyList<int>>(),
        [new(DeadeyeRow, "Ranger1", "Deadeye", Ranger, Deadeye)], new Dictionary<string, int> { ["AscendancyPoints1"] = 2 });

    static InstanceSessionPoe2 Session(bool shown, bool on = true, byte ascendancy = 0)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58, Mana: 48, Name: "Bow", ClassRow: Ranger),
            passives: ascendancy == 0 ? [] : [Poe2Passives.EncodeAscendancy(ascendancy)], questFlags: ["G2_2SaltGolemBossKilled", "AscendancyPoints1"], gold: 1000)
        { Untried = new HashSet<string>(shown ? [InstanceSessionPoe2.AscendancyShown] : []) };
        session.SetUpPassiveRules(Tree, rules: true, ascendancy: on);
        return session;
    }

    // Behind the name in the Player component: its class byte, then the experience.
    static byte CreatedClass(InstanceSessionPoe2 session)
    {
        byte[] name = [3, 0, 0, 0, (byte)'B', 0, (byte)'o', 0, (byte)'w', 0];
        var holding = session.Handle(AreaGenerated, 0).Where(m => m.AsSpan().IndexOf(name) >= 0).ToList();
        var blob = Assert.Single(holding);
        return blob[blob.AsSpan().IndexOf(name) + name.Length];
    }

    [Theory]
    [InlineData(true, true, Deadeye, Ranger | Deadeye << 5)]
    [InlineData(true, true, 0, Ranger)]
    [InlineData(true, false, Deadeye, Ranger)]
    [InlineData(false, true, Deadeye, Ranger)]
    public void The_players_object_has_the_ascendancy_on_its_class(bool shown, bool on, byte ascendancy, byte expected) =>
        Assert.Equal(expected, CreatedClass(Session(shown, on, ascendancy)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_choice_changes_the_class_at_once_when_it_is_shown(bool shown)
    {
        var session = Session(shown);
        session.Handle(AreaGenerated, 0);
        var update = InstanceProgressionPoe2.PlayerClass(session.PlayerId, Ranger | Deadeye << 5);

        var reply = session.Handle([0, (byte)InstancePassivesPoe2.FirstAscendancyChoiceId, 0, DeadeyeRow], 0);

        Assert.Equal(Deadeye, session.AscendancyClass);
        Assert.Equal(shown ? 1 : 0, reply.Count(m => m.AsSpan().SequenceEqual(update)));
        // Component 6, the flags 0x0020 as the client reads them, the byte.
        Assert.Equal([4, 6, 0x20, 0, Ranger | Deadeye << 5], update[^5..]);
    }
}

/// <summary>The character list asks the process' own switch, so nothing else may run beside it.</summary>
[Collection(nameof(AscendancyListPoe2Tests)), CollectionDefinition(nameof(AscendancyListPoe2Tests), DisableParallelization = true)]
public class AscendancyListPoe2Tests
{
    [Theory]
    [InlineData(true, 2 | 1 << 5)]
    [InlineData(false, 2)]
    public void The_character_list_names_the_ascendancy(bool shown, byte expected)
    {
        var before = InstanceSessionPoe2.UntriedDefault;
        try
        {
            InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(shown ? InstanceSessionPoe2.AscendancyShown : "");
            var accounts = new AccountService(new JsonAccountStore());
            var account = accounts.Register("ListAccount", "pw1234").Value!;
            accounts.CreateCharacter(account.Id, "Bow", CharacterClass.Ranger);
            Assert.True(accounts.SetPassives("Bow", [Poe2Passives.EncodeAscendancy(1)]).Ok);
            var session = new LoginServerSession(accounts);
            session.Handle(new AccountLogin(2, account.Name, new byte[32], AccountService.ClientPasswordDigest("pw1234"), new byte[32], false, false, 0x40, 0));

            var list = Assert.Single(session.Handle(new U32Message(0x18, 7)).OfType<CharacterListPoe2>());

            Assert.Equal(expected, Assert.Single(list.Entries).B4e);
        }
        finally { InstanceSessionPoe2.UntriedDefault = before; }
    }
}
