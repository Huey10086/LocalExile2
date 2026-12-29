using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Riverbank's wounded man: his death scene and the first weapon he leaves (Poe2WoundedMan).</summary>
public class WoundedManPoe2Tests
{
    const string Seen = "SamuelZombieAttackSeen";

    static readonly Poe2Items.ItemType Club = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1",
        2040, "Wooden Club", 1886603766, 2, 3, 1, 52869,
        ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Weapon", "Quality", "Sockets"],
        ItemClass: 12, Weapon: new(6, 10, 690, 13, 500), StartingClasses: [6], Attack: new(400, 400), Wieldable: 5);

    // As data/poe2/quest-objects.json has him: rot 0, so his front is towards smaller y.
    static ServerObjectPoe2 Man() => new(Poe2QuestObjects.WoundedMan, 200, 200,
        ["Positioned", "BaseEvents", "Animated", "InteractionAction", "StateMachine", "Functions", "NPC"], SharedStates: [0, 0, 0])
    {
        StateDefaults = [("disabled", 0), ("active", 0), ("prox_trigger", 0)],
        StateRules = Poe2QuestObjects.ServerRulesFor(Poe2QuestObjects.WoundedMan),
        InPlaceParts = Poe2QuestTriggers.PlayedInPlace[Poe2QuestObjects.WoundedMan],
        Talks = new Dictionary<int, NpcTalk>
        {
            [0] = new(0, "Quests", Start: [Seen], Finish: Seen, Script: "Call(StabSequence, triggerer); triggerer.FinishNPCChat();"),
        },
    };

    // A character over several visits: what it saved goes into the next one.
    sealed class Character
    {
        public List<string> Flags = [];
        public List<SavedItem>? Items;   // null: never saved
        public bool LoseFlagSaves;
        public IReadOnlyList<byte[]> Entry = [];   // the last one's messages

        public InstanceSessionPoe2 Enter(bool man = true, Poe2Areas.Area? area = null)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 150, 58), weapon: Club,
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Club.Id] = Club },
                serverObjects: man ? [Man()] : [], questFlags: Flags, items: Items, area: area,
                onQuestFlags: f => { if (!LoseFlagSaves) Flags = [.. f]; }, onItems: i => Items = [.. i]);
            session.DropFlight = true;
            Entry = session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            return session;
        }
    }

    static IReadOnlyList<byte[]> Click(InstanceSessionPoe2 s, uint id, double now) =>
        s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{200:X8}{200:X8}"), now);

    // `from`: the session's time so far, which does not go back.
    static List<byte[]> Talk(InstanceSessionPoe2 s, double from = 0)
    {
        Click(s, s.ServerObjectId(0), from + 1);
        Assert.Contains(s.Tick(from + 30), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(s.ServerObjectId(0))));
        return [.. s.Handle(Convert.FromHexString("00A10000"), from + 31)];
    }

    static void PickUp(InstanceSessionPoe2 s, double now)
    {
        Click(s, Assert.Single(s.GroundItems).Key, now);
        s.Tick(now + 5);
    }

    static int Weapons(InstanceSessionPoe2 s) => s.Weapon1.Count + s.MainInventory.Count + s.GroundItems.Count;

    [Fact]
    public void A_new_character_starts_without_the_weapon_he_has()
    {
        var c = new Character();
        var s = c.Enter();
        Assert.Equal(0, Weapons(s));
        Assert.DoesNotContain(s.PlayerSkills, k => AttackPoe2.Of(k) == new AttackPoe2(6, 10, 690, 13));
        Assert.Contains(Poe2WoundedMan.WeaponOwed, c.Flags);
    }

    [Fact]
    public void His_talk_ends_the_hint_to_talk_to_him()
    {
        var c = new Character();
        var s = c.Enter();
        Assert.DoesNotContain(Poe2QuestTriggers.FirstNpcTutorial, c.Flags);
        Talk(s);
        Assert.Contains(Poe2QuestTriggers.FirstNpcTutorial, c.Flags);
    }

    [Fact]
    public void A_character_who_talked_to_him_before_the_hint_had_an_end_gets_it_at_entry()
    {
        var s = new Character { Flags = [Seen] }.Enter(area: Poe2Areas.ById("G1_1"));
        Assert.Contains(Poe2QuestTriggers.FirstNpcTutorial, s.QuestFlags);
    }

    [Fact]
    public void An_area_without_him_gives_the_weapon_as_before() => Assert.Single(new Character().Enter(man: false).Weapon1);

    [Fact]
    public void His_talk_plays_his_death_in_place_and_holds_the_player_in_front_of_him()
    {
        var s = new Character().Enter();
        var sent = Talk(s);
        uint id = s.ServerObjectId(0);

        var man = s.ServerObject(0);
        Assert.Equal((1, 1), (man.State("disabled"), man.State("active")));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceProgressionPoe2.ComponentUpdate(id, (byte)man.ComponentIndex("StateMachine"), man.StateMachineData())));
        Assert.DoesNotContain(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(id)));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceNpcsPoe2.Talk(0)));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceMovementPoe2.Teleport(s.PlayerId, 200, 192)));
        Assert.Contains(sent, m => m.SequenceEqual(StunPoe2.ActorAnimation(s.PlayerId, 6, 798)));

        // Held for six seconds, then free.
        var move = Convert.FromHexString($"01A500200029090400FF00{0:X8}{unchecked((uint)-20):X8}");
        s.Handle(move, 32);
        for (double t = 32; t < 36.9; t += .1) s.Tick(t);
        Assert.Equal((200, 192), s.Walk.Cell(36.9));
    }

    // A zombie beside the scene's place whose every hit kills: nothing reaches the player while it is held, and the
    // fight goes on when it is free again.
    [Fact]
    public void A_monster_cannot_kill_the_player_while_the_scene_holds_it()
    {
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var zombie = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(204, 192, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(1000, 1000, 1000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 192, 58), serverObjects: [Man()], monsters: [zombie], random: new Random(1));
        s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        Click(s, s.ServerObjectId(0), .1);
        s.Tick(.2);
        s.Handle(Convert.FromHexString("00A10000"), .3);
        Assert.Equal(1, s.ServerObject(0).State("active"));

        var sent = new List<byte[]>();
        for (double t = .4; t < .3 + Poe2WoundedMan.HoldSeconds; t += .05) sent.AddRange(s.Tick(t));
        Assert.Contains(sent, m => Convert.ToHexString(m, 0, 2) == "01C8");   // it does attack
        Assert.Equal(58, s.PlayerLife);

        for (double t = 6.4; t < 10; t += .05) s.Tick(t);
        Assert.Equal(0, s.PlayerLife);
    }

    // Official, 28 Dec, 1.0.1 (one visit): the call within 90 cells, a line as the scene begins, the weapon with the last line 5.575 s
    // later, and "Find Clearfell" about 10.1 s after his talk was closed, not before.
    [Fact]
    public void Find_Clearfell_waits_for_his_words()
    {
        var quests = new Poe2Quests(["Visited-G1_1", Poe2WoundedMan.DyingWords, Seen], []);
        var saved = new List<string>();
        InstanceSessionPoe2 Enter(string[] flags, int y = 80)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, y, 58), weapon: Club, walkSpeed: 10,
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Club.Id] = Club }, serverObjects: [Man()], questFlags: flags,
                quests: quests, area: Poe2Areas.ById("G1_1"), onQuestFlags: f => saved = [.. f]) { DropFlight = true, Barks = true };
            s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            return s;
        }
        static List<int> Lines(IEnumerable<byte[]> sent) =>
            [.. sent.Where(m => (m[0] << 8 | m[1]) == InstanceNpcsPoe2.TextAudioId).Select(m => m[15] << 8 | m[16])];

        Assert.Empty(Lines(Enter([]).Tick(0.1)));                                  // 120 cells away
        var s = Enter([], 115);
        int[] call = Poe2WoundedMan.Speaks ? [Poe2WoundedMan.CallLine] : [];
        Assert.Equal(call, Lines(s.Tick(0.1)));
        Assert.DoesNotContain(Poe2WoundedMan.DyingWords, s.QuestFlags);

        int[] stab = Poe2WoundedMan.Speaks ? [Poe2WoundedMan.StabLine] : [], last = Poe2WoundedMan.Speaks ? [Poe2WoundedMan.LastLine] : [];
        Assert.Equal(stab, Lines(Talk(s)));                                        // at 31
        Assert.Empty(Lines(s.Tick(36.5)));
        Assert.Empty(s.GroundItems);
        Assert.Equal(last, Lines(s.Tick(36.6)));
        Assert.Single(s.GroundItems);
        s.Tick(41);
        Assert.DoesNotContain(Poe2WoundedMan.DyingWords, s.QuestFlags);
        s.Tick(41.2);
        Assert.Contains(Poe2WoundedMan.DyingWords, s.QuestFlags);

        // Left during the scene: the quest is there on the return.
        Assert.Contains(Poe2WoundedMan.DyingWords, Enter(["Visited-G1_1", Seen]).QuestFlags);
    }

    [Fact]
    public void His_weapon_falls_once_and_is_picked_up_once()
    {
        var c = new Character();
        var s = c.Enter();
        Talk(s);
        s.Tick(31 + Poe2WoundedMan.WeaponDropSeconds - .1);
        Assert.Empty(s.GroundItems);
        var sent = s.Tick(31 + Poe2WoundedMan.WeaponDropSeconds);
        var fallen = Assert.Single(s.GroundItems).Value;
        Assert.Contains(sent, m => m.SequenceEqual(DropFlightPoe2Tests.Created(s.GroundItems.Keys.Single(), fallen, falling: true)));
        Assert.Equal((200, 200, Club.Hash), (fallen.GridX, fallen.GridY, fallen.Item.TypeHash));

        // A second talk does nothing: he is not usable, and his option is gone.
        Click(s, s.ServerObjectId(0), 38);
        Assert.DoesNotContain(s.Tick(60), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(s.ServerObjectId(0))));
        s.Handle(Convert.FromHexString("00A10000"), 61);
        s.Tick(90);
        Assert.Single(s.GroundItems);

        PickUp(s, 91);
        Assert.Single(s.MainInventory);
        Assert.DoesNotContain(Poe2WoundedMan.WeaponOwed, c.Flags);

        var again = c.Enter();
        Assert.Equal(1, Weapons(again));
        Assert.Single(again.MainInventory);
        Assert.True(Poe2WoundedMan.IsDead(again.ServerObject(0)));
    }

    [Theory]
    [InlineData(31.5)]   // in the scene
    [InlineData(40)]     // the weapon on the ground
    public void Who_leaves_before_taking_it_finds_him_dead_and_the_weapon_beside_him(double leaves)
    {
        var c = new Character();
        var s = c.Enter();
        Talk(s);
        s.Tick(leaves);

        Assert.Empty(s.TakeGroundItems());           // the next entry lays it down itself
        for (int visit = 0; visit < 3; visit++)
        {
            var back = c.Enter();
            Assert.True(Poe2WoundedMan.IsDead(back.ServerObject(0)));
            var (id, weapon) = Assert.Single(back.GroundItems);
            Assert.Contains(c.Entry, m => m.SequenceEqual(DropFlightPoe2Tests.Created(id, weapon, falling: false)));   // it fell before
            Assert.Equal(1, Weapons(back));
        }
        var last = c.Enter();
        PickUp(last, 1);
        Assert.Single(last.MainInventory);
        Assert.Equal(1, Weapons(c.Enter()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_leaves_the_area_without_it_is_given_it(bool talked)
    {
        var c = new Character();
        var s = c.Enter();
        if (talked) Talk(s);

        Assert.Single(c.Enter(man: false).Weapon1);
        Assert.Single(c.Enter(man: false).Weapon1);
    }

    [Fact]
    public void The_weapon_given_elsewhere_stays_on_a_return_to_him()
    {
        var c = new Character();
        c.Enter();
        c.Enter(man: false);   // nothing is picked up or moved there
        Assert.DoesNotContain(Poe2WoundedMan.WeaponOwed, c.Flags);
        Assert.Contains(c.Items!, i => i.TypeHash == Club.Hash);

        var back = c.Enter();
        Assert.Single(back.Weapon1);
        Talk(back);
        back.Tick(40);
        Assert.Equal(1, Weapons(back));
    }

    [Fact]
    public void A_lost_save_of_the_flag_gives_no_second_weapon()
    {
        var c = new Character();
        var s = c.Enter();
        Talk(s);
        s.Tick(40);
        c.LoseFlagSaves = true;
        PickUp(s, 41);
        c.LoseFlagSaves = false;
        Assert.Contains(Poe2WoundedMan.WeaponOwed, c.Flags);

        Assert.Equal(1, Weapons(c.Enter()));
        Assert.DoesNotContain(Poe2WoundedMan.WeaponOwed, c.Flags);
    }

    [Fact]
    public void Another_character_has_his_own_scene_and_weapon()
    {
        var (a, b) = (new Character(), new Character());
        var (first, second) = (a.Enter(), b.Enter());
        Talk(first);
        first.Tick(40);
        second.Tick(40);
        Assert.Single(first.GroundItems);
        Assert.Empty(second.GroundItems);
        Assert.False(Poe2WoundedMan.IsDead(second.ServerObject(0)));
        Talk(second, 40);
        second.Tick(80);
        Assert.Single(second.GroundItems);
    }

    [Fact]
    public void A_character_from_before_keeps_its_weapon_and_gets_no_second()
    {
        var c = new Character { Items = [new(InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.Weapon1Row), 0, 0, Club.Hash, 1)] };
        var s = c.Enter();
        Assert.Single(s.Weapon1);
        Talk(s);
        s.Tick(40);
        Assert.Equal(1, Weapons(s));

        // One whose scene is over and who has nothing: armed at entry, as before.
        Assert.Single(new Character { Flags = [Seen] }.Enter().Weapon1);
    }
}
