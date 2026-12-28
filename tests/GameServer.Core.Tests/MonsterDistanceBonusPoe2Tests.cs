using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>From how far a monster starts an attack with attack_maximum_action_distance_+: no farther than the client does, which knows the
/// bonus from the skill's record only and else walks the monster up first (PORTING-POE2.md, "The client's walk-in range test").</summary>
[Collection(SharedState.Name)]
public sealed class MonsterDistanceBonusPoe2Tests : IDisposable
{
    readonly bool _sends = Poe2SkillRecordStats.SendsDistanceBonus;
    public void Dispose() => Poe2SkillRecordStats.SendsDistanceBonus = _sends;

    const string Id = "Metadata/Monsters/Mutewind/MutewindWomanSpearCorroded__";
    const int Hand = 19, Bonus = 12;
    const uint Combo = 0x103;

    // The Faridun Spearwoman's melee and combo from monster-skills.json (build 27491293), the cooldown cut to have it at once.
    static readonly Poe2MonsterSkills Table = Poe2MonsterSkills.Parse("""
    {"monsters":[{"id":"Metadata/Monsters/Mutewind/MutewindWomanSpearCorroded__","name":"Faridun Spearwoman","tags":["melee"],"skills":[
     {"effect":1611,"id":"MeleeAtAnimationSpeedComboTEMP","active":"melee","castMs":1000,"levels":[[1,34237,42303]],"types":["Attack"],"role":"move"},
     {"effect":6580,"id":"EmptyActionMutewindBanditCombo","active":"empty_action_attack_2","castMs":1666,"levels":[[1,38904,46864]],"types":["Attack"],"cooldownMs":1,"stats":{"attack_maximum_action_distance_+":12},"role":"move","parts":["MutewindBanditWomanCombo1"]},
     {"effect":6822,"id":"MutewindBanditWomanCombo1","active":"geometry_attack","castMs":1000,"levels":[[1,39230,47166]],"types":["Attack","Hit"],"skillId":10061,"role":"part"}]}]}
    """);

    static Poe2Monster Spearwoman(int x)
    {
        var level = new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10);
        var variety = new Poe2Monsters.Variety(Id, 471, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1500, MaximumAttackDistance: Hand,
            MovementSpeed: 41, MaxAgroRange: 105, AttackEffect: 1611, AttackLevels: [[1, 34237, 42303]], ObjectSize: 2, SecondarySize: 5);
        var m = new Poe2Monster(Id, 471, 10, new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents), variety, level, Poe2Monsters.AttackOf(variety, level));
        return m with { Kit = Poe2MonsterSkills.Build(Table.Find(Id), m) };
    }

    // How far she is from the player when she first starts the combo.
    static double FirstCombo() => FirstStart(Spearwoman(260), 10);

    static double FirstStart(Poe2Monster monster, double seconds)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(1)) { MonsterSkillsEnabled = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        byte[] skill = [0, 0, (byte)(Combo >> 8), (byte)(Combo & 0xff)];
        for (double t = 0; t < seconds; t += 0.033)
            if (s.Tick(t).Any(m => m[0] == InstanceSkillsPoe2.ActionStartedId >> 8 && m[1] == (InstanceSkillsPoe2.ActionStartedId & 0xff) && m.AsSpan(m.Length - 7, 4).SequenceEqual(skill)))
                return s.MonsterCell(0, t).X - 200;
        throw new InvalidOperationException($"not started in {seconds} s");
    }

    static int? Sent() => Spearwoman(230).Kit!.Records.Single(r => r.Id == Combo).SkillStats?
        .Where(s => s.Key == Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.DistanceBonus]).Select(s => (int?)s.Value).SingleOrDefault();

    [Fact]
    public void Without_the_bonus_in_the_record_it_starts_from_the_hands_distance()
    {
        Poe2SkillRecordStats.SendsDistanceBonus = false;
        Assert.Null(Sent());
        Assert.InRange(FirstCombo(), Hand - 2, Hand - 1);     // the maximum - 1, and she walks to one cell less; the client: 17.9, live 2026-12-26 twice
    }

    [Fact]
    public void With_it_in_the_record_it_starts_from_the_sum_as_the_client()
    {
        Poe2SkillRecordStats.SendsDistanceBonus = true;
        Assert.Equal(Bonus, Sent());
        Assert.InRange(FirstCombo(), Hand + 3, Hand + Bonus - 1);     // at the ground: the maximum - 1
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 27 + 40)]
    public void A_melee_range_of_the_skills_own_goes_out_in_the_hands_distance(bool sends, int? distance)
    {
        // The Burdened Wretch's slam in short: melee_range_+ 40 on a hand of 27.
        Poe2SkillRecordStats.SendsDistanceBonus = sends;
        var table = Poe2MonsterSkills.Parse("""{"monsters":[{"id":"M","name":"M","skills":[{"effect":2,"id":"Slam","active":"geometry_attack","castMs":1000,"levels":[[1,1,1]],"types":["Attack"],"stats":{"melee_range_+":40},"role":"move"}]}]}""");
        var m = Spearwoman(230);
        m = m with { Variety = m.Variety! with { MaximumAttackDistance = 27 } };
        var record = Assert.Single(Poe2MonsterSkills.Build(table.Find("M"), m)!.Records);
        Assert.Equal(distance, record.Stats?.Where(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Select(s => (int?)s.Value).SingleOrDefault());
    }

    // The same slam as a move with a cooldown: the range counts once in where the server starts it (27 + 40 - 1) and once in what the client
    // is told (27 + 40), never as a stat of its own beside that sum; without the switch in neither.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_melee_range_of_the_skills_own_counts_once_on_each_side(bool sends)
    {
        Poe2SkillRecordStats.SendsDistanceBonus = sends;
        var table = Poe2MonsterSkills.Parse("""
        {"monsters":[{"id":"M","name":"M","tags":["melee"],"skills":[
         {"effect":1611,"id":"MeleeAtAnimationSpeedComboTEMP","active":"melee","castMs":1000,"levels":[[1,34237,42303]],"types":["Attack"],"role":"move"},
         {"effect":6580,"id":"Slam","active":"empty_action_attack_2","castMs":1666,"levels":[[1,38904,46864]],"types":["Attack"],"cooldownMs":1,"stats":{"melee_range_+":40},"role":"move","parts":["SlamHit"]},
         {"effect":6822,"id":"SlamHit","active":"geometry_attack","castMs":1000,"levels":[[1,39230,47166]],"types":["Attack","Hit"],"skillId":10061,"role":"part"}]}]}
        """);
        var m = Spearwoman(290);
        var variety = m.Variety! with { MaximumAttackDistance = 27 };
        m = m with { Variety = variety, Attack = Poe2Monsters.AttackOf(variety, m.LevelStats!), Kit = null };
        m = m with { Kit = Poe2MonsterSkills.Build(table.Find("M"), m) };

        Assert.Equal(sends ? 40 : 0, m.Kit!.Moves.Single(k => k.SkillId == Combo).MaxCells);
        var record = m.Kit.Records.Single(r => r.Id == Combo);
        Assert.Equal(sends ? 67 : null, record.Stats?.Where(s => s.Key == Poe2StartingSkills.MainHandMaximumAttackDistance).Select(s => (int?)s.Value).SingleOrDefault());
        foreach (var list in new[] { record.Stats, record.SkillStats })
            Assert.DoesNotContain(list ?? [], s => Poe2SkillStatKeys.ByName.TryGetValue("melee_range_+", out uint own) && s.Key == own);
        double from = FirstStart(m, 15);
        // She decides every 0.25 s and walks 41 cells a second, so up to 10 cells less than 66; without, she walks to 25 (27 - 1, one inside).
        Assert.True(sends ? from is >= 55 and <= 66 : from is >= 25 and <= 26, $"it started from {from} cells");
    }

    [Fact]
    public void A_skill_whose_whole_stat_set_goes_out_keeps_its_bonus()
    {
        Poe2SkillRecordStats.SendsDistanceBonus = false;
        var stats = new Dictionary<string, int> { [Poe2SkillRecordStats.DistanceBonus] = Bonus };
        Assert.Equal(Bonus, Poe2SkillRecordStats.KnownDistanceBonus(Poe2SkillRecordStats.For("monster_projectile_weapon", stats, ["base_is_projectile"])));
        Assert.Equal(0, Poe2SkillRecordStats.KnownDistanceBonus(Poe2SkillRecordStats.For("empty_action_attack", stats, [])));
    }
}
