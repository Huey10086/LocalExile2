using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monsters that regenerate life (InstanceSessionPoe2.MonsterRecovery): the healing skills of data/poe2/monster-heals.json,
/// the Healing Nova and a boss's Consecrated Ground, each with it and without it.</summary>
[Collection(SharedState.Name)]
public class MonsterHealsPoe2Tests
{
    const int Full = 1_000_000, Hurt = 100_000;
    static readonly Lazy<Poe2MonsterHeals> Table = new(() => Poe2MonsterHeals.Load(ItemWorldPoe2.Table("monster-heals.json")));
    static readonly Lazy<Poe2MonsterSkills> Skills = new(() => Poe2MonsterSkills.Parse(File.ReadAllText(ItemWorldPoe2.Table("monster-skills.json"))));
    static bool Off => !ItemWorldPoe2.Ready || !File.Exists(ItemWorldPoe2.Table("monster-heals.json"));

    static Poe2Monster At(int x, int y = 200, MonsterRarity rarity = MonsterRarity.Normal, string? mod = null)
    {
        var m = ItemWorldPoe2.Dummies(null, (x, y))[0];
        return m with
        {
            Object = m.Object with { Life = Full, Rarity = rarity },
            Rolled = mod is null ? null : new Poe2MonsterRarity.Rolled(rarity, [], [], new Dictionary<string, int>()) { ModIds = [mod] },
        };
    }

    static InstanceSessionPoe2 World(IReadOnlyList<Poe2Monster> monsters, IReadOnlyList<SavedItem>? items = null)
    {
        var s = ItemWorldPoe2.World(items ?? [], CharacterClass.Warrior, monsters, roll: 0.5);
        (s.MonsterHeals, s.GroundEffectsEnabled) = (Table.Value, true);
        for (int i = 0; i < monsters.Count; i++) SetLife(s, i, Hurt);
        return s;
    }

    static void SetLife(InstanceSessionPoe2 s, int i, int life) =>
        ((int[])typeof(InstanceSessionPoe2).GetField("_monsterLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[i] = life;

    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t <= to + 1e-9; t += 0.05) s.Tick(t); }

    [Fact]
    public void The_nova_heals_the_pack_and_not_its_bearer()
    {
        if (Off) return;
        int[] Lives(string? mod, double until)
        {
            var s = World([At(230, rarity: MonsterRarity.Rare, mod: mod), At(235), At(240, rarity: MonsterRarity.Unique), At(330)]);
            Run(s, 0, until);
            return [.. Enumerable.Range(0, 4).Select(i => s.MonsterLife(i) - Hurt)];
        }
        // 330% a minute for 4 seconds is 22% of the maximum life; a unique gets 300% for 2 seconds, 10%.
        var once = Lives(Poe2MonsterModEffects.HealingNova, 8);
        Assert.Equal((0, 0), (once[0], once[3]));
        Assert.Equal(0.22 * Full, once[1], 2.0);
        Assert.Equal(0.10 * Full, once[2], 2.0);
        // The next comes 9 seconds after the first.
        Assert.Equal(0.44 * Full, Lives(Poe2MonsterModEffects.HealingNova, 17)[1], 3.0);
        Assert.Equal([0, 0, 0, 0], Lives(null, 8));
    }

    // These monsters have no helper: they cast the nova themselves, and its debuff counts once whether helpers are on or not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_nova_slows_the_players_life_recovery_for_four_seconds(bool helpers)
    {
        if (Off) return;
        bool before = Poe2ModHelper.Enabled;
        Poe2ModHelper.Enabled = helpers;
        try { NovaSlows(); }
        finally { Poe2ModHelper.Enabled = before; }
    }

    static void NovaSlows()
    {
        double Rate(InstanceSessionPoe2 s, double at) => s.CombatStats(at).GetValueOrDefault("life_recovery_rate_+%");
        foreach (var (x, expected) in new[] { (215, -60.0), (290, 0.0) })
        {
            var s = World([At(x, rarity: MonsterRarity.Rare, mod: Poe2MonsterModEffects.HealingNova)]);
            Run(s, 0, 2);
            Assert.Equal(expected, Rate(s, 2));
            Run(s, 2.05, 7);
            Assert.Equal(0, Rate(s, 7));
        }
    }

    [Fact]
    public void A_target_that_never_recovers_is_not_healed()
    {
        if (Off) return;
        var s = World([At(230, rarity: MonsterRarity.Rare, mod: Poe2MonsterModEffects.HealingNova), At(235)]);
        ((HashSet<int>)typeof(InstanceSessionPoe2).GetField("_neverRecovers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Add(1);
        Run(s, 0, 8);
        Assert.Equal(Hurt, s.MonsterLife(1));
    }

    [Theory]
    [InlineData("Metadata/Monsters/TwilightOrderSorceror/TwilightOrderSorcerer", "EGTwilightSorcerorCleanse", 0.15)]
    [InlineData("Metadata/Monsters/Cenobite/CenobiteLeash/CenobiteLeash", "MMSCenobiteMortarHeal", 0.15)]
    public void A_healing_move_heals_who_stands_at_its_place(string variety, string move, double share)
    {
        if (Off) return;
        (int Gained, bool Used) After(bool heals)
        {
            var caster = At(225) with
            {
                VarietyId = variety,
                Variety = new Poe2Monsters.Variety(variety, 1, MonsterObjectPoe2.BaseComponents, AttackSpeed: 1000, MaximumAttackDistance: 4, MovementSpeed: 10, MaxAgroRange: 60,
                    AttackEffect: 1195, AttackLevels: [[1, 21391, 26777]]),
                LevelStats = new(60, 100, 10, 10, 10, 10, 10),
            };
            var kit = Poe2MonsterSkills.Build(Skills.Value.Find(variety), caster)!;
            caster = caster with { Kit = kit with { Moves = [.. kit.Moves.Where(m => m.Effect == move)] } };
            Assert.Single(caster.Kit!.Moves);
            var s = World([caster, At(205)]);
            s.MonsterSkillsEnabled = true;
            if (!heals) s.MonsterHeals = Poe2MonsterHeals.Empty;
            SetLife(s, 0, Full);
            for (double t = 0; t < 30; t += 0.05)
            {
                s.Tick(t);
                if (s.MonsterHealingOn(1, t).Count == 0) continue;
                // One cast's worth: the moves are taken away before the next.
                double from = t;
                s.MonsterHeals = Poe2MonsterHeals.Empty;
                Run(s, from + 0.05, from + 5);
                return (s.MonsterLife(1) - Hurt, true);
            }
            return (s.MonsterLife(1) - Hurt, false);
        }
        var with = After(true);
        Assert.True(with.Used);
        Assert.Equal(share * Full, with.Gained, 2.0);
        Assert.Equal((0, false), After(false));
    }

    [Fact]
    public void Magnus_consecrates_the_ground_his_slam_hits()
    {
        if (Off) return;
        var boss = Poe2Bosses.Load(ItemWorldPoe2.Table("bosses.json")).Find("Metadata/Monsters/TwilightOrder/TwilightOrderTenderizer/TwilightOrderTenderizer")!;
        var skill = boss.Skills.Single(k => k.Id == InstanceSessionPoe2.BossGroundCompanions["GATwilightOrderTenderizerGroundSlam"]);
        var spec = InstanceSessionPoe2.BossGroundSpec(skill, (230, 200), (10, 10), "test")!;
        Assert.Equal(("Consecration", 10.0, 60), (spec.Type, spec.Seconds, spec.LifeRegenerationPerMinute));
        var s = World([At(230), At(300)]);
        s.LayGround(spec, 0);
        s.LayGround(spec with { Key = "second" }, 0);
        Run(s, 0, 15);
        // 1% of its maximum life a second for the ten seconds it lies; two do not add up.
        Assert.InRange(s.MonsterLife(1) - Hurt, 0, 0);
        Assert.InRange(s.MonsterLife(0) - Hurt, 0.095 * Full, 0.10 * Full + 1);
    }

    [Fact]
    public void The_light_of_the_oathsworn_removes_elemental_ailments()
    {
        if (Off) return;
        Assert.Equal(["ignited", "chilled", "frozen", "shocked"], Table.Value.Of("EGTwilightSorcerorCleanse")!.Cures);
        Assert.Equal(200, Table.Value.Of("EGCalderaRavageEnduringRoar")!.PerMinute);
        Assert.Null(Table.Value.Of("EASMedicineWomanHeal"));
    }

    // What removes an ignite removes the Flammability too (official notes of 0.3.0); the cure of another ailment leaves it.
    [Fact]
    public void A_cured_ignite_takes_the_flammability_with_it()
    {
        if (Off) return;
        var s = World([At(230)]);
        object a = WornStats.Call(s, "SpellAilmentOf", 0)!;
        ((TimedModifiersPoe2)a.GetType().GetField("Flammability")!.GetValue(a)!).Add(40, 8, 1);
        foreach (var (ailment, left) in new[] { ("chilled", 40.0), ("ignited", 0.0) })
        {
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "CureMonster", 0, ailment, 2.0)!).Count();
            Assert.Equal(left, s.MonsterFlammability(0, 2));
        }
    }
}
