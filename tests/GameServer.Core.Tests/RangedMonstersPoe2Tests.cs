using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 monsters' ranged attacks: the Vile Imp's sling (PORTING-POE2.md, wave 45).</summary>
[Collection(SharedState.Name)]
public class RangedMonstersPoe2Tests : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly IReadOnlyList<GrantedSkillPoe2> WarriorSkills = Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior));
    static readonly Poe2Monsters.LevelStats Level1 = new(1, 20, 10, 10, 0, 0, 0);
    const uint Imp = 0x1001;

    // SlingUrchin1 as monster_varieties.py writes it: its combo melee (five additional stat sets) and its sling,
    // UrchinSlingProjectile (GrantedEffects 1732: SlingUrchinProjectile, 2250 units/s, radius 2, −40 % action distance,
    // the shot leaving at 896 ms of its 1320 ms attack).
    internal static readonly Poe2Monsters.Variety SlingImp = new("Metadata/Monsters/Urchins/SlingUrchin1", 234,
        [.. MonsterObjectPoe2.BaseComponents], Name: "Vile Imp", AttackSpeed: 1320, MinimumAttackDistance: 4,
        MaximumAttackDistance: 6, MovementSpeed: 37, ObjectSize: 2, MaxAgroRange: 105, AttackEffect: 1204,
        AttackLevels: [[1, 21399, 26781, 26782, 26783, 26784, 26785, 26786]],
        Ranged: new(1732, [[1, 22044, 27480]], "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, ActionDistance: -40, ReleaseMs: 896));

    static InstanceSessionPoe2 InWorld(int x, int y = 200, Func<int, int, bool>? walkable = null, Poe2Monsters.Variety? variety = null)
    {
        var v = variety ?? SlingImp;
        var imp = new Poe2Monster(v.Id, v.Row, 1, new MonsterObjectPoe2(x, y, 20, MonsterObjectPoe2.BaseComponents), v, Level1,
            Poe2Monsters.AttackOf(v, Level1), Poe2Monsters.RangedOf(v, Level1));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Skills: WarriorSkills),
            walkable: walkable, monsters: [imp], random: new Random(1));
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);    // the monsters act from time 0
        return session;
    }

    // The imp's n-th action, a throw (each action carries its own number): the order at the player, and it begins in that frame.
    static byte[][] Throw(int x, int y = 200, int n = 1) =>
    [
        InstanceSessionPoe2.Decided(Imp, InstanceSkillsPoe2.ActionStarted(Imp, x, y, 200, 200, ActorSkillsPoe2.FirstSkillId + 1,
            InstanceSessionPoe2.AttackOrderFlags, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.ActionSequence(n), InstanceSessionPoe2.OrderLast)),
        InstanceSessionPoe2.OrderBegins(Imp, true),
    ];

    static bool IsPlayerLife(byte[] m) => m[0] == 0x01 && m[1] == 0xcf;

    [Fact]
    public void The_ranged_attack_comes_from_the_projectile_skill()
    {
        var ranged = Poe2Monsters.RangedOf(SlingImp, Level1)!;

        Assert.Equal(ActorSkillsPoe2.FirstSkillId + 1, ranged.SkillId);
        Assert.Equal((22044u, 27480u), (ranged.EffectsPerLevelRow, ranged.StatSetsPerLevelRow));
        Assert.Null(ranged.AdditionalStatSetRows);
        Assert.Equal(30, ranged.Reach);                                    // 50 cells − 40 %
        Assert.Equal(896, ranged.ContactMs);
        Assert.Equal(1320, ranged.AttackMs);
        Assert.Equal("Metadata/Projectiles/SlingUrchinProjectile", ranged.Projectile!.Id);
        Assert.Equal(2250 / InstanceSessionPoe2.UnitsPerCell, ranged.Projectile.CellsPerSecond, 6);
        Assert.Equal(2 + Poe2Monsters.ShotSlack, ranged.Projectile.Width);
        // Without a melee the sling is the first skill; without one the variety has no ranged attack.
        Assert.Equal(ActorSkillsPoe2.FirstSkillId, Poe2Monsters.RangedOf(SlingImp with { AttackLevels = null }, Level1)!.SkillId);
        Assert.Null(Poe2Monsters.RangedOf(SlingImp with { Ranged = null }, Level1));
        Assert.Null(Poe2Monsters.AttackOf(SlingImp, Level1)!.Projectile);
    }

    [Fact]
    public void The_monster_gets_both_skill_records_with_the_fields_their_effects_need()
    {
        var notes = new List<string>();
        var placed = new Poe2Areas.PlacedObject(SlingImp.Id, null, null, 210, 200, 0);
        var imp = Poe2Monsters.InArea([placed], new Dictionary<string, Poe2Monsters.Variety> { [SlingImp.Id] = SlingImp }, 1, [Level1], notes).Single();

        var skills = imp.Object.Skills!;
        Assert.Equal([ActorSkillsPoe2.FirstSkillId, ActorSkillsPoe2.FirstSkillId + 1], skills.Select(s => s.Id));
        Assert.Equal(5, skills[0].AdditionalStatSetRows!.Count);           // the combo melee's five stat sets
        Assert.Null(skills[1].AdditionalStatSetRows);                      // the sling has none
        Assert.False(skills[1].Minion);
        Assert.NotNull(imp.Ranged);

        // A record's bytes: 5 more per additional stat set reference, 1 more per stats list, 1 for a minion list.
        static int Length(GrantedSkillPoe2 s) { var w = new BlobWriter(); ActorSkillsPoe2.WriteRecord(w, s); return w.ToArray().Length; }
        Assert.Equal(Length(skills[1]) + 5 * 6, Length(skills[0] with { Stats = skills[1].Stats }));
        Assert.Equal(Length(skills[1]) + 1, Length(skills[1] with { Minion = true }));
        Assert.True(Poe2Monsters.Skill(Poe2Monsters.RangedOf(SlingImp with { Ranged = SlingImp.Ranged! with { Minion = true } }, Level1)!).Minion);
        Assert.True(Poe2Monsters.Skill(Poe2Monsters.AttackOf(SlingImp with { AttackMinion = true }, Level1)!).Minion);
    }

    [Fact]
    public void The_lab_is_told_of_a_shot_that_hits()
    {
        var session = InWorld(220);
        var told = new List<string>();
        session.MonsterTrace = l => { if (l.StartsWith("blow ", StringComparison.Ordinal)) told.Add(l); };
        for (double t = 0; t <= 1.3; t += 0.05) session.Tick(t);
        string line = Assert.Single(told);
        Assert.Contains(" kind=shot at=220,200 shape=path ", line);
        Assert.EndsWith("inside=1 result=hit", line);
    }

    [Fact]
    public void The_generators_ranged_entry_loads()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                [{"id":"Metadata/Monsters/Urchins/SlingUrchin1","row":234,"components":["Positioned"],"attackSpeed":1320,
                  "attackEffect":1204,"attackLevels":[[1,21399,26781]],
                  "ranged":{"effect":1732,"levels":[[1,22044,27480]],"projectile":"Metadata/Projectiles/SlingUrchinProjectile",
                    "speed":2250,"radius":2,"actionDistance":-40,"releaseMs":896}}]
                """);
            var v = Poe2Monsters.Load(path)[SlingImp.Id];

            Assert.Equal(new Poe2Monsters.RangedSkill(1732, v.Ranged!.Levels, "Metadata/Projectiles/SlingUrchinProjectile", 2250, 2, -40, false, 896), v.Ranged);
            Assert.Equal([1, 22044, 27480], v.Ranged.Levels.Single());
            Assert.False(v.AttackMinion);
        }
        finally { File.Delete(path); }
    }

    // A later act's monster without a kit, its skill with the fields monster_varieties.py writes for the record (the
    // numbers are the test's): its projectiles are shared between its clip's contacts.
    static readonly Poe2Monsters.Variety Spitter = SlingImp with
    {
        Ranged = SlingImp.Ranged! with
        {
            Active = "monster_projectile_spell", UseTarget = true, SkillId = 1001, Types = ["Spell", "Projectile"], Spell = new(1, 0, 0.8, 1.2), ContactsMs = [500, 800, 1100], ReleaseMs = 500,
            Stats = new Dictionary<string, int> { ["number_of_additional_projectiles"] = 3 },
            Flags = ["base_is_projectile", "distribute_projectiles_over_contact_points"],
        },
    };

    [Fact]
    public void Without_a_kit_the_record_still_makes_the_client_fire()
    {
        var keys = Poe2SkillStatKeys.ByName;
        var stats = Poe2Monsters.Skill(Poe2Monsters.RangedOf(Spitter, Level1)!).RecordStats!.ToDictionary(s => s.Key, s => s.Value);

        Assert.Equal(1, stats[keys["skill_fires_projectiles"]]);
        Assert.Equal(1, stats[keys["virtual_base_number_of_projectiles"]]);
        Assert.Equal(1001, stats[keys["skill_behaviour_variation"]]);
        Assert.Equal(4, Poe2Monsters.RangedOf(Spitter, Level1)!.Projectile!.Volley!.Count);
        // A file written before the fields: the record as before, one projectile.
        Assert.Null(Poe2Monsters.Skill(Poe2Monsters.RangedOf(SlingImp, Level1)!).SkillStats);
    }

    // The releases of a variety's throws until a time, ticked every 10 ms.
    static List<(double At, int[] Clones)> Releases(Poe2Monsters.Variety variety, double until)
    {
        var session = InWorld(220, variety: variety);
        var releases = new List<(double At, int[] Clones)>();
        var last = session.LastMonsterVolley;
        for (int n = 0; n <= until * 100; n++)
        {
            session.Tick(n / 100.0);
            if (ReferenceEquals(last, session.LastMonsterVolley)) continue;
            last = session.LastMonsterVolley;
            releases.Add((n / 100.0, [.. last.Select(f => (int)f.CloneIndex)]));
        }
        return releases;
    }

    [Fact]
    public void Without_a_kit_contacts_past_the_attack_time_still_release_one_by_one()
    {
        // The Surgical Experimentalist's case: its clip's contacts begin after its AttackSpeed (1.32 s here).
        var releases = Releases(Spitter with { Ranged = Spitter.Ranged! with { ReleaseMs = 2000, ContactsMs = [2000, 2300, 2600] } }, 4.5);

        Assert.Equal([[2, 3], [4], [5]], releases.Select(r => r.Clones));     // no second throw before the last contact
        Assert.Equal([2.0, 2.3, 2.6], releases.Select(r => r.At), (a, b) => Math.Abs(a - b) < 0.011);
        // Without the list of contacts: the whole volley at the known release, not half-way through the attack time.
        Assert.Equal(2.0, Releases(Spitter with { Ranged = Spitter.Ranged! with { ReleaseMs = 2000, ContactsMs = null } }, 2.5).Single().At, 0.011);
    }

    [Fact]
    public void Contacts_due_in_one_tick_release_in_that_tick()
    {
        var session = InWorld(220, variety: Spitter with { Ranged = Spitter.Ranged! with { ContactsMs = [500, 500, 500, 500] } });
        session.Tick(0);
        session.Tick(0.51);

        Assert.Equal(5, session.LastMonsterVolley.Single().CloneIndex);         // the fourth of four
    }

    [Fact]
    public void Without_a_kit_a_projectile_deals_its_own_skills_damage()
    {
        static Poe2Monsters.ShotProjectile Shot(Poe2Monsters.RangedSkill r) => Poe2Monsters.RangedOf(SlingImp with { Ranged = r }, Level1)!.Projectile!;
        var hand = Poe2Monsters.RangedOf(SlingImp, Level1)!;
        var spell = new Poe2MonsterSkills.SpellData(2, 0, 0.8, 1.2);
        var weapon = SlingImp.Ranged! with { Active = "monster_projectile_weapon", Multiplier = -2500 };

        Assert.Equal((hand.MinimumDamage, hand.MaximumDamage), hand.Projectile!.Damage);    // a file without the fields
        Assert.Equal(Poe2MonsterSkills.Scaled(hand, 0.75), Shot(weapon).Damage);
        Assert.Equal(Poe2MonsterSkills.SpellHit(spell, 0, 1), Shot(weapon with { Active = "monster_projectile_spell", Multiplier = 0, Spell = spell }).Damage);
        // The hand's numbers stay in the record.
        Assert.Equal(hand.MaximumDamage, Poe2Monsters.RangedOf(SlingImp with { Ranged = weapon }, Level1)!.MaximumDamage);
        // base_deal_no_damage: nothing of its own, only its part's.
        var harmless = weapon with { Flags = ["base_deal_no_damage"], Spell = spell };
        Assert.True(Shot(harmless).DealsNothing);
        var burst = Shot(harmless with { Part = new("GSBurst", "geometry_spell", 0, spell) });
        Assert.False(burst.DealsNothing);
        Assert.Equal(Poe2MonsterSkills.SpellHit(spell, 0, 1), burst.Damage);
    }

    [Fact]
    public void Without_a_kit_the_hit_takes_the_projectiles_damage()
    {
        int Taken(Poe2Monsters.RangedSkill r)
        {
            var session = InWorld(220, variety: SlingImp with { Ranged = r });
            for (int n = 0; n <= 125; n++) session.Tick(n / 100.0);
            return 58 - (int)session.PlayerLife;
        }
        var spell = SlingImp.Ranged! with { Active = "monster_projectile_spell", UseTarget = true, Types = ["Spell", "Projectile"], Flags = ["base_is_projectile"],
            Spell = new(4, 0, 1, 1) };

        Assert.Equal(Poe2MonsterSkills.SpellHit(spell.Spell!, 0, 1).Max, Taken(spell));
        Assert.Equal(0, Taken(spell with { Flags = ["base_is_projectile", "base_deal_no_damage"] }));
    }

    [Fact]
    public void Without_a_kit_it_releases_at_every_contact_too()
    {
        var releases = Releases(Spitter, 1.25);

        // 4 projectiles over 3 contacts: 2, 1, 1.
        Assert.Equal([[2, 3], [4], [5]], releases.Select(r => r.Clones));
        Assert.Equal([0.5, 0.8, 1.1], releases.Select(r => r.At), (a, b) => Math.Abs(a - b) < 0.011);
    }

    // Recorded on the official server, 28 Dec 2026, 1.0.1: 12 of 12 slings are ordered with 0x80 at their target, and 0x1ca begins them. The order's form changes neither
    // when the shot leaves nor where it goes: she loses her life at the same tick, and one who walked off its line is still missed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_throw_ordered_as_recorded_flies_as_before(bool walksOff)
    {
        bool was = InstanceSessionPoe2.OrdersAsRecorded;
        try
        {
            List<double> Hits(bool on)
            {
                InstanceSessionPoe2.OrdersAsRecorded = on;
                var s = InWorld(220);
                s.ChaseByOrder = true;
                var hits = new List<double>();
                bool thrown = false;
                for (int k = 0; k < 60; k++)
                {
                    double t = k * 0.033;
                    var sent = s.Tick(t).ToList();
                    int at = sent.FindIndex(m => m is [0x01, 0xc8, ..] && m.AsSpan(2, 4).SequenceEqual(new byte[] { 0, 0, 0x10, 0x01 }));
                    if (at >= 0 && !thrown)
                    {
                        thrown = true;
                        Assert.Equal(on ? 0x80 : 0x408, sent[at][13] << 8 | sent[at][14]);
                        Assert.Equal(on, at + 1 < sent.Count && sent[at + 1] is [0x01, 0xca, ..]);
                        if (walksOff) s.Handle(Convert.FromHexString("00630000BF4C000000"), t + 0.01);     // walks north
                    }
                    if (sent.Any(IsPlayerLife)) hits.Add(t);
                }
                Assert.True(thrown, "it never threw");
                return hits;
            }
            var before = Hits(false);
            Assert.Equal(before, Hits(true));
            Assert.Equal(walksOff, before.Count == 0);
        }
        finally { InstanceSessionPoe2.OrdersAsRecorded = was; }
    }

    [Fact]
    public void In_range_it_throws_from_where_it_stands_and_the_shot_hits_after_its_flight()
    {
        var session = InWorld(220);                                       // 20 cells: out of melee reach (8), in range (30)
        session.ChaseByOrder = true;

        Assert.Equal(Throw(220), session.Tick(0));              // no walk: it keeps its distance
        Assert.Empty(session.Tick(0.89));                                 // the shot leaves at 0.896 s
        Assert.Empty(session.Tick(0.9));
        // 20 cells at 207 cells/s, less the shot's width: about 0.08 s of flight.
        Assert.Empty(session.Tick(0.95));
        var hit = session.Tick(1.0);

        byte angle = InstanceSkillsPoe2.HitAngle(-20, 0);
        // The stone's hit names the throw's first detached clone (kind 0x31, the throw's sequence, index 2), the action that
        // owns the client's own stone (InstanceSessionPoe2.MonsterProjectileHit).
        Assert.Equal(HitPlacesPoe2.WithTheirHits([HitPlacesPoe2.Placed(InstanceSkillsPoe2.ActionHit(Imp, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.MonsterShotHitFlags, angle,
                InstanceSessionPoe2.ActionSequence(1), InstanceSkillsPoe2.FirstDetachedClone), InstanceSessionPoe2.ActionSequence(1), Imp, 2),
            InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, session.PlayerLife), InstanceTasksPoe2.AddRequirementIcon(Imp)]), hit);   // its first hit on her: InstanceSessionPoe2.FightTask
        Assert.True(session.PlayerLife < 58);
        Assert.Empty(session.Tick(1.31));                                 // the throw lasts 1.32 s
        Assert.Equal(Throw(220, n: 3), session.Tick(1.32));                // (each order counts two on)
    }

    [Fact]
    public void A_shot_that_stuns_carries_the_light_stun_in_its_action_hit()
    {
        // Game_POE2_STUN: the damage is dealt first, then the shot's action hit goes out with the stun on it (flag 0x400 and
        // 500 ms), before the life update (InstanceSessionPoe2.Stun.cs).
        var imp = new Poe2Monster(SlingImp.Id, SlingImp.Row, 1, new MonsterObjectPoe2(220, 200, 20, MonsterObjectPoe2.BaseComponents),
            SlingImp, Level1, Poe2Monsters.AttackOf(SlingImp, Level1), Poe2Monsters.RangedOf(SlingImp, Level1));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 24, Skills: WarriorSkills),
            monsters: [imp], random: new Random(1)) { StunMessages = true, LightStunScale = false };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        session.Tick(0.95);
        var hit = session.Tick(1.0);

        // 9 damage (10 ± 20 %, the first draw of seed 1): 18 stun (physical, not melee) against 24 life: 75 %; the stun roll's first draw (seed 82) is 0.57.
        Assert.Equal(15, session.PlayerLife);
        Assert.True(session.PlayerStunned(1.0));
        byte angle = InstanceSkillsPoe2.HitAngle(-20, 0);
        var plain = InstanceSkillsPoe2.ActionHit(Imp, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.MonsterShotHitFlags, angle,
            InstanceSessionPoe2.ActionSequence(1), InstanceSkillsPoe2.FirstDetachedClone);
        Assert.Equal(HitPlacesPoe2.WithTheirHits([HitPlacesPoe2.Placed(StunPoe2.WithLightStun(plain, 500), InstanceSessionPoe2.ActionSequence(1), Imp, 2),
            InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 15), InstanceTasksPoe2.AddRequirementIcon(Imp)]), hit);   // its first hit on her: InstanceSessionPoe2.FightTask
    }

    [Fact]
    public void A_player_who_walks_off_the_line_is_missed()
    {
        var session = InWorld(220);
        session.Tick(0);

        var sent = new List<byte[]>(session.Handle(Convert.FromHexString("00630000BF4C000000"), 0.1));   // walk north
        for (double t = 0.2; t <= 1.3; t += 0.05) sent.AddRange(session.Tick(t));

        Assert.DoesNotContain(sent, IsPlayerLife);
        Assert.Equal(58, session.PlayerLife);
    }

    [Fact]
    public void In_melee_reach_it_swings_its_melee()
    {
        var session = InWorld(205);
        session.ChaseByOrder = true;

        Assert.Equal(InstanceSessionPoe2.Decided(Imp, InstanceSkillsPoe2.ActionStarted(Imp, 205, 200, 200, 200, ActorSkillsPoe2.FirstSkillId,
            InstanceSessionPoe2.AttackOrderFlags, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.ActionSequence(1), InstanceSessionPoe2.OrderLast)),
            MonsterAiPoe2Tests.SwingAtPlayer(session.Tick(0)));
    }

    [Fact]
    public void Out_of_range_it_walks_only_into_its_range()
    {
        var session = InWorld(260);                                       // 60 cells
        session.ChaseByOrder = false;

        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(Imp, -180, 0, 260, 200), session.Tick(0).Single());
        Assert.Equal((224, 200), session.MonsterCell(0, 10));             // 0.8 × 30 cells from the player
    }

    [Fact]
    public void With_a_wall_in_the_line_it_does_not_throw_and_a_shot_stops_at_a_wall()
    {
        // A wall at x = 210 from y = 190 to 210: the imp at (220, 200) has no line to the player.
        bool Walkable(int x, int y) => !(x == 210 && y >= 190 && y <= 210);
        var blocked = InWorld(220, walkable: Walkable);

        Assert.DoesNotContain(blocked.Tick(0), m => m.AsSpan().SequenceEqual(Throw(220)[0]));

        // Thrown in the open, then the wall is the line's: the shot that left is stopped by it (no hit).
        bool wallUp = false;
        var session = InWorld(220, walkable: (x, y) => !wallUp || Walkable(x, y));
        session.ChaseByOrder = true;
        Assert.Equal(Throw(220), session.Tick(0));
        wallUp = true;
        var sent = new List<byte[]>();
        for (double t = 0.9; t <= 1.3; t += 0.05) sent.AddRange(session.Tick(t));
        Assert.DoesNotContain(sent, IsPlayerLife);
    }

    [Fact]
    public void The_throw_can_name_the_player_as_its_target()
    {
        var session = InWorld(220);
        (InstanceSessionPoe2.RangedTargetsPlayer, InstanceSessionPoe2.OrdersAsRecorded) = (true, false);      // (the form before ORDERS_AS_RECORDED)
        try
        {
            Assert.Equal(InstanceSkillsPoe2.ActionStarted(Imp, 220, 200, 200, 200, ActorSkillsPoe2.FirstSkillId + 1,
                InstanceSessionPoe2.MonsterActionFlags, InstanceSessionPoe2.DefaultPlayerId, InstanceSessionPoe2.ActionSequence(1)),
                session.Tick(0).Single());
        }
        finally { (InstanceSessionPoe2.RangedTargetsPlayer, InstanceSessionPoe2.OrdersAsRecorded) = (false, true); }
    }

    [Fact]
    public void A_throw_begun_goes_on_when_the_player_steps_into_melee_reach()
    {
        List<(double At, uint Skill)> Actions(bool close, out List<double> hits)
        {
            var session = InWorld(220);
            var actions = new List<(double, uint)>();
            hits = [];
            for (int k = 0; k <= 160; k++)
            {
                double t = k * 0.02;
                if (close && k == 15) session.Walk.Place(216, 200, t);
                foreach (var m in session.Tick(t))
                {
                    if (m[0] == 0x01 && m[1] == 0xc8) actions.Add((Math.Round(t, 2), Convert.ToHexString(m).Contains((ActorSkillsPoe2.FirstSkillId + 1).ToString("X8")) ? 1u : 0));
                    if (IsPlayerLife(m)) hits.Add(Math.Round(t, 2));
                }
            }
            return actions;
        }
        var far = Actions(false, out _);
        Assert.All(far, a => Assert.Equal(1u, a.Skill));
        var near = Actions(true, out var hits);
        Assert.Equal((0, 1u), near[0]);
        Assert.All(near.Skip(1), a => Assert.Equal(0u, a.Skill));
        Assert.InRange(near[1].At, 1.32, 1.4);                          // not before the throw is over
        Assert.Single(hits, t => t < 1.32);                             // the shot, and no melee with it
        Assert.InRange(hits[0], 0.89, 1.0);
    }

    [Fact]
    public void A_shot_asks_where_the_player_is_at_each_tick_and_not_which_way_the_player_came()
    {
        // 25 cells at 18 cells a second: the shot leaves at 0.9 s and is at the player's cell from about 2.1 to 2.4 s.
        var slow = SlingImp with { Ranged = SlingImp.Ranged! with { Speed = 200 } };
        (double At, int Hits, int Life) Run(Func<double, int> y)
        {
            var s = InWorld(225, variety: slow);
            s.Tick(0);
            double at = 0;
            int hits = 0;
            for (int k = 1; k < 155; k++)
            {
                double t = 0.02 * k;
                if (hits == 0) s.Walk.Place(200, 200 + y(t), t);
                foreach (var m in s.Tick(t)) if (IsPlayerLife(m)) { hits++; at = at == 0 ? t : at; }
            }
            return (Math.Round(at, 2), hits, s.PlayerLife);
        }
        var stands = Run(_ => 0);
        Assert.Equal((2.08, 1), (stands.At, stands.Hits));
        Assert.True(stands.Life < 58);
        (double, int, int) none = (0, 0, 58);
        Func<double, int> Only(double from, double to) => t => t >= from && t < to ? 0 : 15;
        Assert.Equal(none, Run(Only(1.5, 2.0)));                        // over the line before the shot is there
        Assert.Equal(stands, Run(Only(2.0, 2.2)));                      // as it comes
        Assert.Equal((2.3, 1, stands.Life), Run(Only(2.29, 2.4)));      // while it passes: its width and the player's
        Assert.Equal(none, Run(Only(2.5, 3.1)));                        // behind it
        Assert.Equal(1, Run(_ => 3).Hits);
        Assert.Equal(none, Run(_ => 4));
        // From one side to the other between two ticks: the way between is not asked.
        foreach (double at in new[] { 2.05, 2.15, 2.25 }) Assert.Equal(none, Run(t => t < at ? -9 : 9));
    }
}
