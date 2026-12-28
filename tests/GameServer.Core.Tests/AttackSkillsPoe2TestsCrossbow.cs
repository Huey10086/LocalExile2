using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A crossbow gem's reload of 0.8 s and its shot, with early uses and weapon swaps in between: a use before the reload
/// is done starts nothing, costs nothing and takes no bolt, and the loaded bolt is fired and paid for once. The bolt is there at the
/// reload's end; a reload that is cut has loaded nothing (InstanceSessionPoe2.Ammunition.cs).</summary>
public class AttackSkillsPoe2TestsCrossbow
{
    const uint Punch = 0x102, Weapon1 = 3, Weapon2 = 15;
    static readonly uint Rounds = InstanceGemsPoe2.FirstGemSkillId;
    // The reload the tests are about begins here: the first load is the ammunition switch, of AmmoSwitchMs and not of the crossbow.
    const double B = 3;
    const int Cost = 5, Life = 100_000;
    const double Loaded = 0.8;
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static Poe2Items.ItemType Weapon(string name, uint hash, int wieldable, string itemClass, int range, int ms) =>
        new($"Metadata/Items/Weapons/{name}", (int)hash, name, hash, 2, 3, 1, 1, [],
            Weapon: new(100, 100, ms, range, 500), StartingClasses: [6], Wieldable: wieldable, ClassName: itemClass);
    static readonly Poe2Items.ItemType Crossbow = Weapon("Crossbow", 101, Poe2Items.CrossbowWieldable, "Crossbow", 120, 600),
        Club = Weapon("Club", 102, 5, "One Hand Mace", 13, 300);

    static byte[] Use(uint skill, int x) => Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + "00000000");
    static byte[] Swap(byte set) => [0x00, 0xfe, 0x00, set];

    // The crossbow in set I and the club in set II, a monster 5 cells off, one bolt a load.
    sealed class Range
    {
        public readonly InstanceSessionPoe2 Session;
        public double Now;
        public readonly List<double> Starts = [], Debits = [], Hits = [];

        public Range()
        {
            var gem = new Poe2Gems.Gem("Metadata/Items/Gems/SkillGemRounds", 700, "Rounds", 700, 700, 700, 1, Poe2Gems.SkillKind, 1, 100, 0, 0,
                new Poe2Gems.Effect(700, "Rounds", 700, "Rounds", "Rounds"),
                [new Poe2Gems.Level(1, 1, [1], new(0, 0, [new(0, 0, Flags: Poe2Gems.HitFlags.Hidden)], Cost, Shot: new Poe2Gems.Shot(163, "RoundsPlayer", 1, [1],
                    new(0, 0, [new(0, 0, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile)]), Bolts: 1, LoadMs: 800)))],
                SkillTypes: ["CrossbowAmmoSkill", "Attack"], Weapons: [Poe2Items.CrossbowWieldable]);
            var table = new Poe2Gems([gem], []);
            int[] gems = [Poe2Gems.Encode(700, 1, 0)];
            var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(Warrior, Crossbow), Poe2StartingSkills.WeaponSetOneSource);
            Session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 1000, ClassRow: 6,
                    Skills: [.. Poe2StartingSkills.For(Warrior, Crossbow), .. InstanceGemsPoe2.Skills(table, gems, hand)]),
                monsters: [new("Metadata/Monsters/Test/Still", 1736, 2, new MonsterObjectPoe2(205, 200, Life, MonsterObjectPoe2.BaseComponents))],
                random: new Random(1), gems: gems, gemTable: table, weapon: Crossbow,
                itemTypes: new[] { Crossbow, Club }.ToDictionary(t => t.Id),
                items: [new(Weapon1, 0, 0, Crossbow.Hash, 1), new(Weapon2, 0, 0, Club.Hash, 1)]);
            Session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        }

        public void Until(double end)
        {
            while (Now < end - 1e-9)
            {
                Now = Math.Round(Now + 0.01, 2);
                int mana = Session.PlayerMana, life = Session.MonsterLife(0);
                Note(Session.Tick(Now), mana);
                if (Session.MonsterLife(0) < life) Hits.Add(Now);
            }
        }

        public IReadOnlyList<byte[]> Send(double at, params byte[][] messages)
        {
            Until(at);
            var all = new List<byte[]>();
            foreach (var message in messages)
            {
                int mana = Session.PlayerMana;
                var answers = Session.Handle(message, Now);
                Note(answers, mana);
                all.AddRange(answers);
            }
            return all;
        }

        void Note(IEnumerable<byte[]> sent, int mana)
        {
            Starts.AddRange(sent.Where(m => m[0] == 0x01 && m[1] == 0xc8
                && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == Session.PlayerId).Select(_ => Now));
            if (Session.PlayerMana < mana) Debits.Add(Now);
        }

        // The shot of the ammunition by its own id, or what the client asks for with the bolts there are (a reload without any).
        public void Shoot(double at, bool release = true, bool asked = false)
        {
            Until(at);
            Send(at, Use(asked ? Session.NextAmmoUse(Rounds) : Rounds | 1u << 12, 5));
            if (release) Send(at, Release);
        }

        // The switch and its one bolt fired, then the reload from B to B + 0.8 s, let go at once (or held).
        public void Load(bool release = true)
        {
            Send(0, Use(Rounds, 5), Release);
            Assert.Equal([0.0], Starts);
            Assert.Equal(0, Session.LoadedBolts(Rounds));
            Until(InstanceSessionPoe2.AmmoSwitchMs / 1000.0);
            Assert.Equal(1, Session.LoadedBolts(Rounds));
            Shoot(1);
            Until(B);
            Assert.Equal([0.0, 1.0], Starts);
            Assert.Equal(0, Session.LoadedBolts(Rounds));
            Send(B, Use(Rounds, 5));
            if (release) Send(B, Release);
            Assert.Equal([0.0, 1.0, B], Starts);
            Assert.Equal(0, Session.LoadedBolts(Rounds));
            Starts.Clear(); Debits.Clear(); Hits.Clear();
        }

        public void AssertShots(params double[] at)
        {
            at = [.. at.Select(t => Math.Round(B + t, 2))];
            Assert.Equal(at, Starts);
            Assert.Equal(at, Debits);
            Assert.Equal(at.Length, Hits.Count);
            Assert.All(at.Zip(Hits), s => Assert.InRange(s.Second - s.First, 0.05, 0.7));
        }
    }

    // While the load is the player's action the client's queue holds the next use (400 ms at most).
    [Theory]
    [InlineData(0.3, null)]
    [InlineData(0.5, Loaded)]
    [InlineData(0.79, Loaded)]
    [InlineData(0.8, 0.8)]
    [InlineData(1.2, 1.2)]
    public void A_use_during_the_load_fires_only_when_it_is_done(double pressed, double? fired)
    {
        var range = new Range();
        range.Load();
        range.Shoot(B + pressed);
        range.Until(B + 3);
        range.AssertShots(fired is double at ? [at] : []);
        Assert.Equal(fired is null ? 1 : 0, range.Session.LoadedBolts(Rounds));
    }

    // A swing of 0.3 s takes the reload's place as the player's action: nothing is loaded, also not later, and the next use of the
    // crossbow reloads from the start. Held on, it then fires.
    [Theory]
    [InlineData(0.2, 0.55, false)]
    [InlineData(0.2, 0.79, false)]
    [InlineData(0.2, 0.8, false)]
    [InlineData(0.2, 1.5, false)]
    [InlineData(0.2, 0.55, true)]
    [InlineData(0.2, 0.79, true)]
    [InlineData(0.2, 0.8, true)]
    [InlineData(0.48, 0.79, true)]                                        // the swing ends just before the reload would have
    public void A_reload_that_was_cut_has_loaded_nothing_and_starts_over(double cut, double pressed, bool holds)
    {
        var range = new Range();
        range.Load();
        range.Send(B + cut, Swap(1), Use(Punch, 1), Release);
        Assert.Equal([B + cut], range.Starts);
        range.Starts.Clear();
        range.Send(B + pressed, Swap(0));
        Assert.Equal(0, range.Session.LoadedBolts(Rounds));
        range.Shoot(B + pressed, release: !holds);
        Assert.Equal([Math.Round(B + pressed, 2)], range.Starts);         // the reload
        Assert.Equal(range.Starts, range.Debits);                         // this gem has a cost of its own beside the shot's
        range.Starts.Clear(); range.Debits.Clear();
        range.Until(B + pressed + Loaded - 0.01);
        Assert.Equal(0, range.Session.LoadedBolts(Rounds));
        range.Until(B + pressed + Loaded + 0.1);
        if (holds) range.Send(range.Now, Release);
        range.Until(B + 4);
        range.AssertShots(holds ? [pressed + Loaded] : []);
        Assert.Equal(holds ? 0 : 1, range.Session.LoadedBolts(Rounds));
    }

    // The club neither fires the loaded bolt nor loses it; the crossbow then fires it.
    [Theory]
    [InlineData(0.9)]
    [InlineData(1.5)]
    public void Another_weapon_does_not_fire_the_loaded_bolt(double tried)
    {
        var range = new Range();
        range.Load();
        range.Send(B + 0.85, Swap(1));
        range.Shoot(B + tried, release: false, asked: true);
        range.Until(B + 3);
        range.AssertShots();

        range.Send(B + 3, Swap(0));
        Assert.Equal(1, range.Session.LoadedBolts(Rounds));
        range.Until(B + 4);
        range.AssertShots();                                              // the refused use left no hold behind
        range.Shoot(B + 4);
        range.Until(B + 6);
        range.AssertShots(4);
        Assert.Equal(0, range.Session.LoadedBolts(Rounds));
    }

    [Fact]
    public void A_use_refused_for_the_weapon_does_not_wait_for_the_crossbow()
    {
        var range = new Range();
        range.Load();
        range.Send(B + 0.85, Swap(1), Use(Punch, 1), Release);
        range.Starts.Clear();
        Assert.Empty(range.Send(B + 1.2, Use(range.Session.NextAmmoUse(Rounds), 5)));
        range.Send(B + 1.25, Swap(0));
        range.Until(B + 3);
        range.AssertShots();
        Assert.Equal(1, range.Session.LoadedBolts(Rounds));
    }

    [Fact]
    public void A_held_reload_ends_with_the_swap_and_keeps_its_bolt()
    {
        var range = new Range();
        range.Load(release: false);
        range.Send(B + 0.3, Swap(1));
        range.Until(B + 2);
        range.Send(B + 2, Swap(0));
        range.Until(B + 3);
        range.AssertShots();
        Assert.Equal(1, range.Session.LoadedBolts(Rounds));
    }
}
