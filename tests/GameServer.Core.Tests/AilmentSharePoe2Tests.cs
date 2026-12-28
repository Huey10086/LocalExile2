using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>How long whole characters keep monsters of their level chilled, shocked and ignited at the full damage: a measure for the
/// log, by hits as the server counts them (AilmentHitSeen). It needs the data tables, and PROBE_AILMENTS=<file to write>, as it takes minutes.</summary>
[Collection(Name)]
public class AilmentSharePoe2Tests(ITestOutputHelper output) : SharedState
{
    const double Frame = 1 / 30.0;
    const int Many = 2_000_000_000;
    static bool Asked => PresetWorldPoe2.Ready && Environment.GetEnvironmentVariable("PROBE_AILMENTS") is { Length: > 0 };

    void Note(string text)
    {
        output.WriteLine(text);
        File.AppendAllText(Environment.GetEnvironmentVariable("PROBE_AILMENTS")!, text + "\n");
    }

    static readonly Lazy<Poe2MonsterRarity.Table> Rarities = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
        Poe2MonsterResistances.Load(PresetWorldPoe2.Table("monster-resistances.json")).Attach(Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json"))));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));

    const string Zombie = "Metadata/Monsters/Zombies/Farmer/FarmerZombieMedium";

    // A monster of the level with its rarity's own stats and no affix; `endless`: its thresholds are as they are, its life never ends.
    static Poe2Monster Foe(int level, MonsterRarity rarity, bool endless, int x, int y)
    {
        var plain = Poe2Monsters.InArea([new(Zombie, null, null, x, y, 0)], Varieties.Value, (byte)level, Levels.Value, []).Single() with { Attack = null, Ranged = null };
        var m = rarity == MonsterRarity.Normal ? plain : Poe2MonsterRarity.With(plain, Poe2MonsterRarity.Create(Rarities.Value, rarity, [], []));
        return endless ? m with { Object = m.Object with { Life = Many } } : m;
    }

    PresetWorldPoe2.Saved Skills = PresetWorldPoe2.Default;
    uint SkillOf(string name) => InstanceGemsPoe2.GemSkillId((byte)Skills.Gems.Where(g => !Poe2Gems.IsSupport(g)).Select(Poe2Gems.Decode).First(g => PresetWorldPoe2.Gems.FindRow(g.Row)!.Name == name).Slot);

    void Fight(string what, Func<IReadOnlyList<Poe2Monster>, InstanceSessionPoe2> enter, int level, MonsterRarity rarity, bool endless, string[] skills, double seconds, int seeds, bool pack = false)
    {
        var hits = new List<InstanceSessionPoe2.AilmentHit>();
        double alive = 0, chilled = 0, shocked = 0, ignited = 0, frozen = 0, all = 0, none = 0;
        int foes = 0, dead = 0, everShocked = 0, everIgnited = 0, everChilled = 0;
        uint life = 0;
        for (int seed = 1; seed <= seeds; seed++)
        {
            var at = pack ? new[] { (225, 200), (229, 204), (229, 196), (233, 200), (222, 206), (222, 194) } : [(225, 200)];
            var s = enter([.. at.Select(p => Foe(level, rarity, endless, p.Item1, p.Item2))]);
            life = (uint)s.MonsterLife(0);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));
            WornStats.Set(s, "_random", new Random(seed));      // the preset's world gives every session the same one: shock and ignite roll on it
            s.AilmentRandom = new Random(seed);
            s.StunRandom = new Random(seed);
            s.Arrange("life", 0.01, "on");
            s.Arrange("mana", 0.01, "on");
            var first = new double[at.Length];
            var (sh, ig, ch) = (new bool[at.Length], new bool[at.Length], new bool[at.Length]);
            s.AilmentHitSeen = h => { hits.Add(h); if (first[h.Monster] == 0) first[h.Monster] = h.At; sh[h.Monster] |= h.Shocked; ig[h.Monster] |= h.Ignited; ch[h.Monster] |= h.Chilled; };
            int turn = 0;
            double next = 1 + 0.003 * seed, t = 0.05;
            for (; t < 1 + seconds; t += Frame)
            {
                int target = Enumerable.Range(0, at.Length).FirstOrDefault(i => s.MonsterLife(i) > 0, -1);
                if (target < 0) break;
                if (t >= next)
                {
                    uint skill = SkillOf(skills[turn++ % skills.Length]);
                    var (x, y) = s.MonsterCell(target, t);
                    s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(target), (int)x, (int)y), t);
                    s.Handle(SkillsWestWorldPoe2.Release, t + 0.001);
                    next = t + 0.09;      // asked again and again: the server holds each use until the one before it is over
                }
                s.Tick(t);
                for (int i = 0; i < at.Length; i++)
                    if (first[i] > 0 && s.MonsterLife(i) > 0)
                    {
                        bool c = s.MonsterChillSlow(i, t) > 0, z = s.MonsterShockFactor(i, t) > 1, f = s.MonsterIgnitedUntil(i) > t, k = s.IsMonsterFrozen(i, t);
                        alive += Frame;
                        if (c) chilled += Frame;
                        if (z) shocked += Frame;
                        if (f) ignited += Frame;
                        if (k) frozen += Frame;
                        if (c && z && f) all += Frame;
                        if (!c && !z && !f) none += Frame;
                    }
            }
            foes += first.Count(f => f > 0);
            dead += Enumerable.Range(0, at.Length).Count(i => s.MonsterLife(i) <= 0);
            everShocked += sh.Count(b => b); everIgnited += ig.Count(b => b); everChilled += ch.Count(b => b);
        }
        string Of(double part) => alive <= 0 ? "-" : (100 * part / alive).ToString("0");
        double threshold = hits.Count == 0 ? 1 : hits[0].Threshold;
        double Mean(Func<InstanceSessionPoe2.AilmentHit, double> of) => hits.Count == 0 ? 0 : hits.Average(of);
        string Share(Func<InstanceSessionPoe2.AilmentHit, double> of) => (100 * Mean(of) / threshold).ToString("0.0");
        Note($"## {what} | level {level} {rarity}{(endless ? " endless" : "")}{(pack ? " pack of 6" : "")} | life {life} | threshold {threshold:0} | foes {foes}, dead {dead}, alive {alive / Math.Max(1, foes):0.00} s each | hits/s a foe {hits.Count / Math.Max(0.01, alive):0.0}, hits a foe {hits.Count / (double)Math.Max(1, foes):0.0}");
        Note($"   per hit, % of the threshold: fire {Share(h => h.Fire)}, cold for the chill {Share(h => h.Chilling)}, for the freeze {Share(h => h.Freezing)}, lightning after the defences {Share(h => h.Shocking)}; mean Flammability {Mean(h => h.Flammability):0.0} %, shock rolls won {100 * Mean(h => h.Shocked ? 1 : 0):0.0} %, ignite {100 * Mean(h => h.Ignited ? 1 : 0):0.0} %, chills {100 * Mean(h => h.Chilled ? 1 : 0):0.0} %");
        Note($"   % of the time: chilled {Of(chilled)}, shocked {Of(shocked)}, ignited {Of(ignited)}, frozen {Of(frozen)}, all three {Of(all)}, none {Of(none)} | ever on a foe: chilled {everChilled}, shocked {everShocked}, ignited {everIgnited} of {foes}");
        foreach (var g in hits.GroupBy(h => (h.SkillId, h.Critical)).OrderByDescending(g => g.Count()))
        {
            double M(Poe2DamageType type) => g.Average(h => (double)h.Rolled.Where(r => r.Type == type).Sum(r => r.Amount));
            Note($"     skill {g.Key.SkillId:x}{(g.Key.Critical ? " critical" : "")}: {g.Count()} hits, physical {M(Poe2DamageType.Physical):0}, fire {M(Poe2DamageType.Fire):0}, cold {M(Poe2DamageType.Cold):0}, lightning {M(Poe2DamageType.Lightning):0}, chaos {M(Poe2DamageType.Chaos):0}");
        }
    }

    // Each skill's hits as the panel has them.
    void Sheet(InstanceSessionPoe2 s)
    {
        using var sheet = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(s.Arrange("sheet", 1).Result.Data));
        foreach (var k in sheet.RootElement.GetProperty("skills").EnumerateArray())
            Note($"{k.GetProperty("name")}: {k.GetProperty("usesPerSecond")} a second, critical {k.GetProperty("criticalChance")} %, {k.GetProperty("damage")}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_reference_Deadeye()
    {
        if (!Asked) return;
        Whole("the level 88 reference", PresetWorldPoe2.Default, 88);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_Deadeye_on_mana()
    {
        if (!Asked) return;
        (InstanceSessionPoe2.UntriedDefault, Poe2ModSkills.Several) = (InstanceSessionPoe2.UntriedFrom(null), false);
        (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
        Whole("the level 100 mana build", PresetWorldPoe2.Named("lightning-arrow-mana"), 100);
    }

    void Whole(string name, PresetWorldPoe2.Saved built, int own)
    {
        Note("# " + name);
        InstanceSessionPoe2 Enter(IReadOnlyList<Poe2Monster> m) => PresetWorldPoe2.Entered(built, own, m);
        Skills = built;
        Note($"rules {InstanceSessionPoe2.CombatRulesDefault}, bar {InstanceSessionPoe2.StunBarDefault}");
        Sheet(Enter([]));
        string[] arrow = ["Lightning Arrow"], rods = ["Lightning Rod", "Lightning Rod", "Lightning Arrow", "Lightning Arrow", "Lightning Arrow", "Lightning Arrow"];
        foreach (int level in new[] { 65, 75, 80, 83 })
        {
            Fight("arrow", Enter, level, MonsterRarity.Normal, false, arrow, 10, 40, pack: true);
            Fight("arrow", Enter, level, MonsterRarity.Rare, false, arrow, 30, 100);
            Fight("arrow", Enter, level, MonsterRarity.Unique, false, arrow, 60, 40);
        }
        Fight("arrow", Enter, 80, MonsterRarity.Unique, true, arrow, 30, 4);
        Fight("rods and arrows", Enter, 80, MonsterRarity.Unique, true, rods, 30, 4);
    }
}
