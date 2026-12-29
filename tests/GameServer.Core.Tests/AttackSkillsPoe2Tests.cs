using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Player attack skills from their gems' data (K2, InstanceSessionPoe2.Attacks.cs): the shape each attack takes,
/// its attack speed and damage, projectiles with pierce and splash, a jump, the crossbow's ammo, the weapon requirement
/// and the stun the hits build up.</summary>
[Collection(SharedState.Name)]
public sealed class AttackSkillsPoe2Tests : IDisposable
{
    // Its shots leave and land at their own times here, not at the beats after them (ArrowArrivalPoe2Tests).
    readonly bool _onBeats = InstanceSessionPoe2.ArrowsOnBeats;
    public AttackSkillsPoe2Tests() => InstanceSessionPoe2.ArrowsOnBeats = false;
    public void Dispose() => InstanceSessionPoe2.ArrowsOnBeats = _onBeats;

    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
    static readonly uint GemId = InstanceGemsPoe2.FirstGemSkillId;

    static Poe2Items.ItemType Weapon(string name, int wieldable, int min, int max, int ms, int range) =>
        new($"Metadata/Items/Weapons/{name}", 1, name, 1, 2, 3, 1, 1, [], Weapon: new(min, max, ms, range, 500), Wieldable: wieldable);

    static readonly Poe2Items.ItemType Club = Weapon("Club", 5, 6, 10, 690, 13);
    static readonly Poe2Items.ItemType Bow = Weapon("Bow", Poe2Items.BowWieldable, 10, 10, 800, 120);
    static readonly Poe2Items.ItemType Crossbow = Weapon("Crossbow", Poe2Items.CrossbowWieldable, 10, 10, 625, 120);

    // A gem with the attack data (gems.json "skillTypes", "weapons") at level 1.
    static Poe2Gems.Gem Gem(int row, string name, string[] types, int[]? weapons, Poe2Gems.Combat combat) =>
        new($"Metadata/Items/Gems/SkillGem{row}", row, name, (uint)row, row, row, 1, Poe2Gems.SkillKind, 1, 100, 0, 0,
            new Poe2Gems.Effect(row, name, (uint)row, name, name), [new Poe2Gems.Level(1, 1, [1], combat)],
            SkillTypes: types, Weapons: weapons);

    static readonly Poe2Gems.Gem Boneshatter = Gem(572, "Boneshatter", ["Attack", "MeleeSingleTarget", "Melee", "Area"], [5, 10],
        new(0, 0, [new(0, 0, Flags: Poe2Gems.HitFlags.Area)], AttackSpeed: -40));
    static readonly Poe2Gems.Gem LightningArrow = Gem(524, "Lightning Arrow", ["Attack", "Projectile", "RangedAttack", "Area", "Bow"], [6],
        new(0, 0, [new(-2000, 32, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile)], AttackSpeed: -10));
    static readonly Poe2Gems.Gem GlacialLance = Gem(585, "Glacial Lance", ["Attack", "Projectile", "RangedAttack"], [6],
        new(0, 0, [new(0, 0, Projectiles: 1, Pierce: Poe2Gems.PierceAll, Flags: Poe2Gems.HitFlags.Projectile)]));
    static readonly Poe2Gems.Gem LeapSlam = Gem(490, "Leap Slam", ["Attack", "Melee", "Slam", "Area", "Travel", "Jumping"], [5, 10],
        new(650, 0, [new(1000, 3, Flags: Poe2Gems.HitFlags.Area)]));   // 2.8 cells (AreaCells), the test's geometry
    static readonly Poe2Gems.Gem FragmentationRounds = Gem(4312, "Fragmentation Rounds", ["CrossbowAmmoSkill", "Attack"], [18],
        new(0, 0, [new(0, 0, Flags: Poe2Gems.HitFlags.Hidden)], Shot: new Poe2Gems.Shot(163, "FragmentationRoundsPlayer", 5471, [6955],
            new(0, 0, [new(-8000, 0, Projectiles: 10, Pierce: 2, Flags: Poe2Gems.HitFlags.Projectile)]), Bolts: 1, LoadMs: 800)));
    static readonly Poe2Gems.Gem Heavy = Gem(9001, "Heavy Strike", ["Attack", "MeleeSingleTarget", "Melee"], null,
        new(0, 0, [new(30000, 0, Stun: 500)]));

    // The Warrior at (200, 200) with `weapon` in hand and `gem` in slot 0, among still monsters of `life` life.
    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, int life, params (int X, int Y)[] monsters) =>
        InWorld(weapon, gem, life, null, null, monsters);

    static InstanceSessionPoe2 InWorld(Poe2Items.ItemType? weapon, Poe2Gems.Gem gem, int life, Dictionary<string, Poe2Items.ItemType>? flasks,
        Poe2Monsters.Variety? body, params (int X, int Y)[] monsters)
    {
        int[] gems = [Poe2Gems.Encode(gem.Row, 1, 0)];
        var table = new Poe2Gems([gem], []);
        var hand = new InstanceGemsPoe2.Hand(Poe2StartingSkills.MainHandStats(Warrior, weapon), weapon is null ? (byte)0 : Poe2StartingSkills.WeaponSetOneSource);
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6,
            Skills: [.. Poe2StartingSkills.For(Warrior), .. InstanceGemsPoe2.Skills(table, gems, hand)]);
        var list = monsters.Select(z => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(z.X, z.Y, (uint)life, MonsterObjectPoe2.BaseComponents), body)).ToList();
        var session = new InstanceSessionPoe2(player, monsters: list, random: new Random(1), gems: gems, gemTable: table,
            itemTypes: flasks, startingFlasks: flasks is not null);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static byte[] UseAt(uint skill, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    static byte[] UseOn(uint skill, uint target, int x, int y) =>
        Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF08" + target.ToString("X8") + x.ToString("X8") + y.ToString("X8"));

    // C→S 0x1ac: the held button let go.
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static IEnumerable<string> Ids(IEnumerable<byte[]> messages) => messages.Select(m => Convert.ToHexString(m, 0, 2));

    [Fact]
    public void Each_attack_takes_the_shape_its_skill_types_give()
    {
        Assert.Equal(AttackShapePoe2.Strike, AttacksPoe2.ShapeOf(Boneshatter, Boneshatter.Levels[0].Combat));
        // 1.0 names the type "Strike".
        var named = Boneshatter with { SkillTypes = ["Attack", "Strike", "Melee", "Area"] };
        Assert.Equal(AttackShapePoe2.Strike, AttacksPoe2.ShapeOf(named, named.Levels[0].Combat));
        Assert.Equal(AttackShapePoe2.Projectile, AttacksPoe2.ShapeOf(LightningArrow, LightningArrow.Levels[0].Combat));
        Assert.Equal(AttackShapePoe2.Leap, AttacksPoe2.ShapeOf(LeapSlam, LeapSlam.Levels[0].Combat));
        Assert.Equal(AttackShapePoe2.Ammo, AttacksPoe2.ShapeOf(FragmentationRounds, FragmentationRounds.Levels[0].Combat));
        var combat = new Poe2Gems.Combat(0, 0, [new(0, 24, Flags: Poe2Gems.HitFlags.Area)]);
        Assert.Equal(AttackShapePoe2.Slam, AttacksPoe2.ShapeOf(Gem(1, "Earthquake", ["Attack", "Melee", "Slam", "Area"], null, combat), combat));
        Assert.Equal(AttackShapePoe2.Rain, AttacksPoe2.ShapeOf(Gem(2, "Rain of Arrows", ["Attack", "RangedAttack", "Area", "Rain"], null, combat), combat));
        Assert.Equal(AttackShapePoe2.Charge, AttacksPoe2.ShapeOf(Gem(3, "Shield Charge", ["Attack", "Melee", "Area", "Travel", "Channel"], null, combat), combat));
        Assert.Equal(AttackShapePoe2.Escape, AttacksPoe2.ShapeOf(Gem(4, "Escape Shot", ["Attack", "RangedAttack", "Area", "Jumping"], null, combat), combat));
        Assert.Equal(AttackShapePoe2.Escape, AttacksPoe2.ShapeOf(Gem(5, "Disengage", ["Attack", "Melee", "Jumping"], null, combat with { AddedReach = -8 }), combat with { AddedReach = -8 }));
        Assert.Equal(AttackShapePoe2.Strike, AttacksPoe2.ShapeOf(Gem(8, "Staggering Palm", ["Attack", "Melee", "MeleeSingleTarget", "Buff"], null, combat), combat));
        // Not attacks: a spell, a herald, an older gem without skill types.
        Assert.Null(AttacksPoe2.ShapeOf(Gem(6, "Spark", ["Spell", "Projectile"], null, combat), combat));
        Assert.Null(AttacksPoe2.ShapeOf(Gem(7, "Herald of Ice", ["Attack", "Buff", "Persistent"], null, combat), combat));
        Assert.Null(AttacksPoe2.ShapeOf(Boneshatter with { SkillTypes = null }, combat));
    }

    [Fact]
    public void The_attack_speed_divides_the_weapon_time_and_the_multiplier_scales_its_damage()
    {
        Assert.Equal(1.15, AttacksPoe2.AttackSeconds(690, new(0, 0, [], AttackSpeed: -40)), 6);     // 60 % of the speed
        Assert.Equal(1.69, AttacksPoe2.AttackSeconds(690, new(1000, 0, [])), 6);                   // Rolling Slam's added second
        Assert.Equal(0.69 / 1.4, AttacksPoe2.AttackSeconds(690, new(0, 0, [], AttackSpeed: 40)), 6); // Ice Strike's 140 %
        Assert.Equal((8, 8), AttacksPoe2.Damage(new AttackPoe2(10, 10, 800, 60), new(-2000, 0)));
        Assert.Equal((2, 2), AttacksPoe2.Damage(new AttackPoe2(10, 10, 800, 60), new(-8000, 0)));
        Assert.True(AttacksPoe2.WeaponAllows(Boneshatter, 5));
        Assert.False(AttacksPoe2.WeaponAllows(Boneshatter, 0));
        Assert.True(AttacksPoe2.WeaponAllows(Heavy, 0));                                     // no requirement
        var volley = AttacksPoe2.Volley((10, 0), 3);
        Assert.Equal(3, volley.Count);
        Assert.Equal(1, volley[1].X, 6);
        Assert.Equal(-volley[0].Y, volley[2].Y, 6);
    }

    [Fact]
    public void A_bow_attack_reads_the_hand_as_ranged()
    {
        var skill = new GrantedSkillPoe2(1, 1, 1, Poe2StartingSkills.MainHandStats(Warrior, Bow));

        Assert.Equal(new AttackPoe2(10, 10, 800, AttackPoe2.RangedAttackRange, Projectile: true, Ranged: true), AttackPoe2.Of(skill));
        Assert.Equal(Poe2Items.BowWieldable, AttackPoe2.WieldableOf(skill));
        // A gem's skill is judged with weapon set I's hands once a weapon is in hand, even without its basic attack.
        Assert.Equal(Poe2StartingSkills.WeaponSetOneSource,
            InstanceGemsPoe2.HandOf([new(Poe2StartingSkills.PunchId, 0, 0, Poe2StartingSkills.MainHandStats(Warrior, Bow))]).Source);
    }

    [Fact]
    public void Boneshatter_strikes_its_target_at_the_contact_of_its_slower_swing()
    {
        var session = InWorld(Club, Boneshatter, 100, (201, 200), (205, 200));

        Assert.Equal(["01C8"], Ids(session.Handle(UseOn(GemId, session.MonsterId(0), 201, 200), 0)));
        // 690 ms at 60 % speed: 1150 ms, the hit at half.
        Assert.DoesNotContain("01CF", Ids(session.Tick(0.5)));
        var hit = Ids(session.Tick(0.6)).Where(id => id != "02FF").ToList();     // (02FF: the task a monster gets once with its first loss of life)
        Assert.Equal(["01CD", "01CF"], hit);
        Assert.InRange(session.MonsterLife(0), 90, 94);
        Assert.Equal(100, session.MonsterLife(1));
    }

    [Fact]
    public void A_skill_the_hand_cannot_use_is_refused()
    {
        var session = InWorld(Club, LightningArrow, 100, (210, 200));

        Assert.Empty(session.Handle(UseAt(GemId, 10, 0), 0));
        Assert.Empty(session.Handle(UseOn(GemId, session.MonsterId(0), 210, 200), 0));
        session.Tick(2);
        Assert.Equal(100, session.MonsterLife(0));
    }

    [Fact]
    public void Lightning_arrow_strikes_the_first_monster_on_its_line_and_the_ones_round_it()
    {
        // In line at 10 cells, beside it at 12 (2 cells off), and one far off the line.
        var session = InWorld(Bow, LightningArrow, 100, (210, 200), (212, 202), (200, 232));

        Assert.Equal(["01C8"], Ids(session.Handle(UseAt(GemId, 20, 0), 0)));
        session.Tick(1.5);

        Assert.Equal(92, session.MonsterLife(0));                       // 80 % of 10
        Assert.Equal(92, session.MonsterLife(1));                       // in the 32-unit area
        Assert.Equal(100, session.MonsterLife(2));
    }

    [Fact]
    public void An_arrow_shot_at_a_monster_leaves_towards_where_the_monster_was_when_the_attack_began()
    {
        // The monster steps from (210, 200) to (200, 220) before the contact. The client's fire aims at the action's
        // +0x150, set from the target object when the action starts (AimAtStart), so the volley goes to (210, 200) and
        // misses; with Game_POE2_AIM_AT_START=0 it turns to the monster at the release (ReleaseAim) and hits.
        var session = InWorld(Bow, LightningArrow, 100, (210, 200));
        var walk = session.MonsterWalkOf(0);
        walk.Speed = 200;
        walk.Go((200, 220), 0);
        session.Handle(UseOn(GemId, session.MonsterId(0), 210, 200), 0);
        session.Tick(1.5);
        Assert.Equal(100, session.MonsterLife(0));

        var live = InWorld(Bow, LightningArrow, 100, (210, 200));
        live.AimsAtStart = false;
        walk = live.MonsterWalkOf(0);
        walk.Speed = 200;
        walk.Go((200, 220), 0);
        live.Handle(UseOn(GemId, live.MonsterId(0), 210, 200), 0);
        live.Tick(1.5);
        Assert.Equal(92, live.MonsterLife(0));

        var ground = InWorld(Bow, LightningArrow, 100, (210, 200));
        walk = ground.MonsterWalkOf(0);
        walk.Speed = 200;
        walk.Go((200, 220), 0);
        ground.Handle(UseAt(GemId, 10, 0), 0);
        ground.Tick(1.5);
        Assert.Equal(100, ground.MonsterLife(0));
    }

    // Lightning Arrow with its effect's id and release flags (gems.json, LightningArrowPlayer): its Projectiles row is known
    // by name (CollisionCandidateRadius 1).
    static readonly Poe2Gems.Gem RealLightningArrow = LightningArrow with
    {
        Effect = new Poe2Gems.Effect(524, "LightningArrowPlayer", 524, "lightning_arrow", "Lightning Arrow",
            Sets: [new Poe2Gems.StatSet("LightningArrowPlayer", ["base_is_projectile", "projectile_uses_contact_position",
                "projectile_uses_contact_direction", "check_for_targets_between_initiator_and_projectile_source"], new Dictionary<string, int>())]),
    };

    [Fact]
    public void A_point_blank_arrow_starts_on_the_monster_between_the_player_and_the_bow()
    {
        // The monster in the next cell, the aim 20 cells on: the arrow's spawn (ahead of the player) is pulled back onto it, and it is struck
        // there by its own size (0x141d12470), so it needs its body.
        var session = InWorld(Bow, RealLightningArrow, 100, null, ItemWorldPoe2.ZombieBody, (201, 200));
        session.Handle(UseAt(GemId, 20, 0), 0);
        session.Tick(1.5);
        Assert.Equal(0, session.LastRelease!.Value.Release.Between);
        Assert.Equal(92, session.MonsterLife(0));

        // The same shot without the release geometry starts at the player's cell and flies on past a body of size 0
        // only when it samples its cell; the old line had no corridor.
        var old = InWorld(Bow, RealLightningArrow, 100, (201, 200));
        old.ProjectileGeometry = false;
        old.Handle(UseAt(GemId, 20, 0), 0);
        old.Tick(1.5);
        Assert.Null(old.LastRelease);
    }

    [Fact]
    public void An_arrow_shot_at_the_players_own_cell_goes_the_way_the_clients_seed_turns_it()
    {
        var session = InWorld(Bow, RealLightningArrow, 100);
        session.Handle(UseAt(GemId, 0, 0), 0);
        session.Tick(1.5);
        var moved = Poe2Projectiles.OwnCellAim((200, 200), new(0x8001, 0, 0, 0, session.PlayerId));
        var release = session.LastRelease!.Value.Release;
        Assert.Equal(moved, release.AimCell);
        var way = release.Target - release.Spawn;
        var aimed = Poe2Projectiles.CentreOf(moved) - release.Origin;
        Assert.True(way.X * aimed.X + way.Y * aimed.Y > 0.99f * way.Length * aimed.Length);
    }

    [Fact]
    public void A_grenade_strikes_nothing_in_flight_and_bursts_at_the_aim_after_its_fuse()
    {
        // Explosive Grenade: Grenade + DetonatesAfterTime, a 3000 ms fuse, a 20-unit area (gems.json).
        var grenade = Gem(5000, "Explosive Grenade", ["Attack", "RangedAttack", "Area", "Grenade", "DetonatesAfterTime", "Projectile"], null,
            new(0, 0, [new(0, 20, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile | Poe2Gems.HitFlags.Area)])) with
        {
            Effect = new Poe2Gems.Effect(5000, "ExplosiveGrenadePlayer", 5000, "explosive_grenade", "Explosive Grenade",
                Sets: [new Poe2Gems.StatSet("ExplosiveGrenadePlayer", ["base_is_projectile"], new Dictionary<string, int> { ["base_skill_detonation_time"] = 3000 })]),
        };
        // One monster on the way (beyond the 2 m burst, 20 cells), one at the aim.
        var session = InWorld(Bow, grenade, 100, (210, 200), (240, 200));
        Assert.Equal(["01C8"], Ids(session.Handle(UseAt(GemId, 40, 0), 0)));
        session.Handle(Release, 0);
        for (double t = 0.05; t <= 3.0; t += 0.05) session.Tick(t);
        Assert.Equal([100, 100], [session.MonsterLife(0), session.MonsterLife(1)]);   // still on its fuse
        for (double t = 3.0; t <= 4.5; t += 0.05) session.Tick(t);
        Assert.Equal(100, session.MonsterLife(0));
        Assert.True(session.MonsterLife(1) < 100);
    }

    [Fact]
    public void Trarthan_Ingenuity_throws_a_grenade_with_a_mace_for_ten_mana_flask_charges()
    {
        var grenade = Gem(5000, "Explosive Grenade", ["Attack", "RangedAttack", "Area", "Grenade", "DetonatesAfterTime", "Projectile"], [18],
            new(0, 0, [new(0, 20, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile | Poe2Gems.HitFlags.Area)]));
        var flask = new Poe2Items.ItemType(Poe2Items.LesserManaFlask, 2632, "Lesser Mana Flask", 2132925928, 1, 2, 1, 36530,
            ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: new(2, 0, 50, 20, 15, 10));
        var session = InWorld(Club, grenade, 100, new Dictionary<string, Poe2Items.ItemType> { [flask.Id] = flask }, null, (240, 200));
        int Charges() => Assert.Single(session.Flasks).Item.Charges;
        Assert.Empty(session.Handle(UseAt(GemId, 40, 0), 0));   // a mace without the keystone
        Assert.Equal(15, Charges());

        session.BonusPlayerStats[Poe2PassiveStats.TrarthanIngenuity] = 1;
        Assert.Contains("01C8", Ids(session.Handle(UseAt(GemId, 40, 0), 0)));
        session.Handle(Release, 0);
        Assert.Equal(5, Charges());
        for (double t = 0.05; t <= 5; t += 0.05) session.Tick(t);
        Assert.Empty(session.Handle(UseAt(GemId, 40, 0), 5));   // too few charges left
        Assert.Equal(5, Charges());
    }

    // A bow of 0.8 s at Lightning Arrow's 90 %: 0.889 s; twice as fast with 100 % increased. The record had told the client
    // the speed, the server's own clock had not, and every second press came to nothing (2026-12-25).
    [Theory]
    [InlineData(0, 0.89)]
    [InlineData(100, 0.45)]
    public void The_players_attack_speed_counts_in_the_time_between_two_attacks(int increased, double enough)
    {
        int Starts(double every)
        {
            var session = InWorld(Bow, LightningArrow, 10_000, (240, 200));
            if (increased != 0) session.BonusPlayerStats["attack_speed_+%"] = increased;
            int starts = 0;
            for (int k = 0; k < 8; k++)
            {
                starts += Ids(session.Handle(UseOn(GemId, session.MonsterId(0), 240, 200), k * every)).Count(m => m == "01C8");
                session.Handle(Release, k * every + 0.01);
                for (double t = 0.02; t < every - 0.005; t += 0.01) starts += Ids(session.Tick(k * every + t)).Count(m => m == "01C8");
            }
            return starts;
        }
        Assert.Equal(8, Starts(enough));
        Assert.True(Starts(enough / 2) <= 5);
    }

    [Fact]
    public void A_projectile_that_never_collides_lands_its_area_at_the_aim()
    {
        // Freezing Salvo: ProjectileNoCollision + GroundTargetedProjectile, a 12-unit area.
        var salvo = Gem(5001, "Freezing Salvo", ["Attack", "Projectile", "RangedAttack", "Area", "ProjectileNoCollision", "GroundTargetedProjectile"], [6],
            new(0, 0, [new(0, 12, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile | Poe2Gems.HitFlags.Area)]));
        var session = InWorld(Bow, salvo, 100, (205, 200), (220, 200));
        session.Handle(UseAt(GemId, 20, 0), 0);
        session.Handle(Release, 0);
        for (double t = 0.05; t <= 2; t += 0.05) session.Tick(t);
        Assert.Equal(100, session.MonsterLife(0));
        Assert.True(session.MonsterLife(1) < 100);
    }

    [Fact]
    public void An_attack_projectile_flies_at_its_rows_speed()
    {
        Assert.Equal(5400 / InstanceSessionPoe2.UnitsPerCell, InstanceSessionPoe2.AttackProjectileSpeed("LightningArrowPlayer"), 6);
        Assert.Equal(InstanceSessionPoe2.ProjectileCellsPerSecond, InstanceSessionPoe2.AttackProjectileSpeed("Lightning Arrow"), 6);
    }

    [Fact]
    public void A_piercing_projectile_goes_through_every_monster_on_its_line()
    {
        var pierce = InWorld(Bow, GlacialLance, 100, (210, 200), (220, 200), (230, 200));
        pierce.Handle(UseAt(GemId, 1, 0), 0);
        pierce.Tick(1.5);
        Assert.Equal([90, 90, 90], [pierce.MonsterLife(0), pierce.MonsterLife(1), pierce.MonsterLife(2)]);

        var stop = InWorld(Bow, GlacialLance with { Levels = [new(1, 1, [1], new(0, 0, [new(0, 0, Projectiles: 1, Flags: Poe2Gems.HitFlags.Projectile)]))] },
            100, (210, 200), (220, 200));
        stop.Handle(UseAt(GemId, 1, 0), 0);
        stop.Tick(1.5);
        Assert.Equal([90, 100], [stop.MonsterLife(0), stop.MonsterLife(1)]);
    }

    [Fact]
    public void Leap_slam_carries_the_player_to_the_aim_and_slams_there()
    {
        var session = InWorld(Club, LeapSlam, 100, (215, 200), (201, 200));

        session.Handle(UseAt(GemId, 15, 0), 0);
        // 690 + 650 ms, the landing at half.
        session.Tick(0.6);
        Assert.Equal((200, 200), session.Walk.Cell(0.6));
        session.Tick(0.7);

        Assert.Equal((215, 200), session.Walk.Cell(0.7));
        Assert.InRange(session.MonsterLife(0), 89, 93);                 // 110 % of 6–10: 7–11, in the landing's area
        Assert.Equal(100, session.MonsterLife(1));                      // where the player left
    }

    [Fact]
    public void A_crossbow_ammo_gem_loads_then_fires_its_bolts()
    {
        // One cell off the aim: the client's fan of ten (Poe2Projectiles.Fan, 120° / 9 a step) puts its two middle bolts
        // 6.7° either side, 0.58 cells off the line 5 cells out.
        var session = InWorld(Crossbow, FragmentationRounds, 100, (205, 201));

        session.Handle(UseAt(GemId, 5, 0), 0);
        session.Handle(Release, 0.1);
        Assert.Equal(0, session.LoadedBolts(GemId));                     // the switch takes 300 ms
        session.Tick(1.0);
        Assert.Equal(1, session.LoadedBolts(GemId));
        Assert.Equal(100, session.MonsterLife(0));                       // the load deals nothing

        Assert.Empty(session.Handle(UseAt(GemId, 5, 0), 1.0));           // full: the ammunition's own skill fires nothing
        session.Handle(UseAt(GemId | 1u << 12, 5, 0), 1.0);
        session.Handle(Release, 1.1);
        Assert.Equal(0, session.LoadedBolts(GemId));
        session.Tick(2.0);
        // Ten bolts at 20 % of 10 (2 each); the fan's middle one on that side reaches the monster 5 cells off.
        Assert.InRange(session.MonsterLife(0), 80, 98);
    }

    [Fact]
    public void A_hit_that_reaches_the_threshold_heavy_stuns_the_monster()
    {
        // Unarmed, 400 % of 2–8 (8–32) at six times the stun: at least 48 build-up against a threshold of 40 life, which
        // the hit leaves alive. The hit lands at half of 606 ms.
        var session = InWorld(null, Heavy, 40, (201, 200));

        session.Handle(UseOn(GemId, session.MonsterId(0), 201, 200), 0);
        Assert.False(session.MonsterStunned(0, 0.2));
        session.Tick(0.4);

        Assert.InRange(session.MonsterLife(0), 8, 32);
        Assert.True(session.MonsterStunned(0, 0.5));
        Assert.True(session.MonsterHeavyStunned(0, 2.2));                  // heavy: 2 s (Monster.ot)
        Assert.False(session.MonsterStunned(0, 2.4));
        Assert.Equal(0, session.MonsterStunShare(0));                       // the build-up starts again
    }

    [Fact]
    public void With_the_switch_a_heavy_stun_is_shown_on_the_monster_and_taken_off_at_its_end()
    {
        var session = InWorld(null, Heavy, 40, (201, 200));
        session.StunMessages = true;
        uint monster = session.MonsterId(0);

        session.Handle(UseOn(GemId, monster, 201, 200), 0);
        var hit = session.Tick(0.4).ToList();

        // After its life: the HeavyStun animation for 2 s (the hit at 0.303 s, so a little less from the tick) and the stat.
        int life = hit.FindIndex(m => m[0] == 0x01 && m[1] == 0xcf && BitConverter.ToUInt32([.. m.AsSpan(2, 4).ToArray().Reverse()]) == monster);
        int anim = hit.FindIndex(m => m[0] == 0x01 && m[1] == 0xfc);
        Assert.True(life >= 0 && anim > life);
        Assert.Equal(StunPoe2.HeavyStunAnimation, (ushort)(hit[anim][17] << 8 | hit[anim][18]));
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(monster, [(StunPoe2.IsHeavyStunnedKey, 1)]), hit);
        Assert.Contains(InstanceCombatPoe2.StatsUpdate(monster, [(StunPoe2.IsHeavyStunnedKey, 0)]), session.Tick(2.5));
    }

    [Fact]
    public void The_gem_table_loads_the_attack_values()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gems-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"skills":[
             {"id":"Metadata/Items/Gem/SkillGemFragmentationRounds","row":4312,"name":"Fragmentation Rounds","hash":2026335422,"kind":"skill","skillTypes":["CrossbowAmmoSkill","Attack"],"weapons":[18],"effect":{"row":164,"id":"FragmentationRoundsAmmoPlayer","hash":1},"levels":[[1,5511,[6955],{"attackMs":0,"reach":0,"hits":[[0,0,0,0,0,0,4]],"mana":7,"shot":{"effect":163,"id":"FragmentationRoundsPlayer","gepl":5471,"rows":[6855,6895],"attackMs":0,"reach":0,"hits":[[-8000,0,10,2,0,0,1]],"bolts":1,"loadMs":800}}]]},
             {"id":"Metadata/Items/Gems/SkillGemBoneshatter","row":572,"name":"Boneshatter","hash":2,"kind":"skill","effect":{"row":129,"id":"BoneshatterPlayer","hash":3},"levels":[[1,4824,[1],{"attackMs":0,"reach":0,"hits":[[0,0,0,0,0,-100,2]],"speed":-40}]]}
            ],"uncut":[]}
            """);
        try
        {
            var table = Poe2Gems.Load(path);
            var frag = table.FindRow(4312)!;
            Assert.True(frag.Is("CrossbowAmmoSkill"));
            Assert.Equal([18], frag.Weapons!);
            var shot = frag.Levels[0].Combat!.Shot!;
            Assert.Equal((163, 5471u, 1, 800), (shot.EffectRow, shot.EffectsPerLevelRow, shot.Bolts, shot.LoadMs));
            Assert.Equal([new Poe2Gems.Hit(-8000, 0, 10, 2, 0, 0, Poe2Gems.HitFlags.Projectile)], shot.Combat.Hits);
            var bone = table.FindRow(572)!.Levels[0].Combat!;
            Assert.Equal(-40, bone.AttackSpeed);
            Assert.Equal(new Poe2Gems.Hit(0, 0, 0, 0, 0, -100, Poe2Gems.HitFlags.Area), bone.Hits[0]);
            Assert.Null(table.FindRow(572)!.SkillTypes);
        }
        finally { File.Delete(path); }
    }
}
